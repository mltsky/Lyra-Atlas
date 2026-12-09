using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace MusicBeePlugin
{
    // Passo 3: edição de tags e capas (com backup e desfazer).
    public partial class Plugin
    {
        private const int TagSliceSize = 5;          // arquivos por fatia, para não travar a UI do MusicBee
        private const int MaxBackups = 50;
        private const int MaxBatchFiles = 20000;
        private const int MaxCoverBytes = 20 * 1024 * 1024;

        // Nome usado no protocolo → campo do MusicBee.
        private static readonly Dictionary<string, MetaDataType> EditableFields = new Dictionary<string, MetaDataType>
        {
            { "title", MetaDataType.TrackTitle },
            { "artist", MetaDataType.Artist },
            { "album", MetaDataType.Album },
            { "album_artist", MetaDataType.AlbumArtistRaw },
            { "year", MetaDataType.Year },
            { "genre", MetaDataType.Genre },
            { "track_no", MetaDataType.TrackNo },
            { "track_count", MetaDataType.TrackCount },
            { "disc_no", MetaDataType.DiscNo },
            { "disc_count", MetaDataType.DiscCount },
            { "composer", MetaDataType.Composer },
            { "conductor", MetaDataType.Conductor },
            { "grouping", MetaDataType.Grouping },
            { "publisher", MetaDataType.Publisher },
            { "mood", MetaDataType.Mood },
            { "bpm", MetaDataType.BeatsPerMin },
            { "comment", MetaDataType.Comment },
            { "lyrics", MetaDataType.Lyrics },
            { "rating", MetaDataType.Rating },
            { "love", MetaDataType.RatingLove }
        };

        private sealed class JobItem
        {
            public string Url;
            public Dictionary<string, string> Changes = new Dictionary<string, string>();
            public string CoverFile; // usado só no desfazer
        }

        private sealed class TagBackup
        {
            public string Id;
            public DateTime Created;
            public List<Dictionary<string, object>> Entries = new List<Dictionary<string, object>>();
        }

        private sealed class TagJob
        {
            public string Id;
            public string Kind; // set_tags, set_cover, undo
            public ClientConnection Client;
            public List<JobItem> Items = new List<JobItem>();
            public byte[] CoverData;
            public int Next;
            public int Done;
            public bool Cancelled;
            public List<Dictionary<string, object>> Failures = new List<Dictionary<string, object>>();
            public TagBackup Backup; // null no desfazer
        }

        private TagJob tagJob;

        private string BackupDir
        {
            get { return Path.Combine(dataDir, "backups"); }
        }

        private bool TryHandleTagCommand(ClientConnection client, Dictionary<string, object> msg, string cmd,
            out bool ok, out string error)
        {
            ok = true;
            error = null;

            switch (cmd)
            {
                case "get_tags":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }

                        Dictionary<string, object> tags = new Dictionary<string, object>();
                        foreach (KeyValuePair<string, MetaDataType> kv in AllEditableFields())
                            tags[kv.Key] = mbApiInterface.Library_GetFileTag(url, kv.Value);

                        Dictionary<string, object> props = new Dictionary<string, object>();
                        props["kind"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Kind);
                        props["format"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Format);
                        props["size"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Size);
                        props["channels"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Channels);
                        props["sample_rate"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.SampleRate);
                        props["bitrate"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Bitrate);
                        props["duration"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Duration);
                        props["play_count"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.PlayCount);
                        props["skip_count"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.SkipCount);
                        props["last_played"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.LastPlayed);
                        props["date_added"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.DateAdded);
                        props["date_modified"] = mbApiInterface.Library_GetFileProperty(url, FilePropertyType.DateModified);

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "tags";
                        m["url"] = url;
                        m["tags"] = tags;
                        m["properties"] = props;
                        m["unmapped_fields"] = UnmappedExtraFields();
                        m["custom_slots"] = BuildCustomSlots(url);
                        SendTo(client, m);
                        return true;
                    }

                case "set_tags":
                    {
                        string[] urls = GetStringList(msg, "urls");
                        object rawTags;
                        Dictionary<string, object> tagsObj = null;
                        if (msg.TryGetValue("tags", out rawTags)) tagsObj = rawTags as Dictionary<string, object>;

                        if (urls.Length == 0 || tagsObj == null || tagsObj.Count == 0) { ok = false; error = "missing_urls_or_tags"; return true; }
                        if (urls.Length > MaxBatchFiles) { ok = false; error = "too_many_files"; return true; }

                        Dictionary<string, string> changes = new Dictionary<string, string>();
                        foreach (KeyValuePair<string, object> kv in tagsObj)
                        {
                            MetaDataType knownField;
                            if (!TryGetField(kv.Key, out knownField)) { ok = false; error = FieldError(kv.Key); return true; }
                            changes[kv.Key] = kv.Value == null ? "" : Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                        }

                        TagJob job = NewTagJob("set_tags", client, true);
                        foreach (string u in urls)
                        {
                            JobItem item = new JobItem();
                            item.Url = u;
                            item.Changes = changes;
                            job.Items.Add(item);
                        }
                        ok = StartTagJob(job, out error);
                        return true;
                    }

                case "set_tags_each":
                    {
                        // each song its own changes, in one job (the genre clean-up: each song's own new genre)
                        object rawItems;
                        IEnumerable list = msg.TryGetValue("items", out rawItems) ? rawItems as IEnumerable : null;
                        if (list == null) { ok = false; error = "missing_urls_or_tags"; return true; }
                        TagJob job = NewTagJob("set_tags", client, true);
                        foreach (object raw in list)
                        {
                            Dictionary<string, object> entry = raw as Dictionary<string, object>;
                            if (entry == null) continue;
                            object u, t;
                            string url = entry.TryGetValue("url", out u) ? Convert.ToString(u, CultureInfo.InvariantCulture) : "";
                            Dictionary<string, object> tags = entry.TryGetValue("tags", out t) ? t as Dictionary<string, object> : null;
                            if (string.IsNullOrEmpty(url) || tags == null) continue;
                            Dictionary<string, string> changes = new Dictionary<string, string>();
                            foreach (KeyValuePair<string, object> kv in tags)
                            {
                                MetaDataType knownField;
                                if (!TryGetField(kv.Key, out knownField)) continue;
                                changes[kv.Key] = kv.Value == null ? "" : Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                            }
                            if (changes.Count == 0) continue;
                            JobItem item = new JobItem();
                            item.Url = url;
                            item.Changes = changes;
                            job.Items.Add(item);
                        }
                        if (job.Items.Count == 0) { ok = false; error = "missing_urls_or_tags"; return true; }
                        if (job.Items.Count > MaxBatchFiles) { ok = false; error = "too_many_files"; return true; }
                        ok = StartTagJob(job, out error);
                        return true;
                    }

                case "set_cover":
                    {
                        string[] urls = GetStringList(msg, "urls");
                        string b64 = GetString(msg, "data");
                        if (urls.Length == 0 || string.IsNullOrEmpty(b64)) { ok = false; error = "missing_urls_or_data"; return true; }
                        if (urls.Length > MaxBatchFiles) { ok = false; error = "too_many_files"; return true; }

                        byte[] data;
                        try
                        {
                            int comma = b64.IndexOf(',');
                            if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0) b64 = b64.Substring(comma + 1);
                            data = Convert.FromBase64String(b64);
                            if (data.Length == 0 || data.Length > MaxCoverBytes) throw new Exception("size");
                            using (MemoryStream ms = new MemoryStream(data))
                            using (Image check = Image.FromStream(ms)) { /* só valida que é uma imagem */ }
                        }
                        catch
                        {
                            ok = false;
                            error = "invalid_image";
                            return true;
                        }

                        TagJob job = NewTagJob("set_cover", client, true);
                        job.CoverData = data;
                        foreach (string u in urls)
                        {
                            JobItem item = new JobItem();
                            item.Url = u;
                            job.Items.Add(item);
                        }
                        ok = StartTagJob(job, out error);
                        return true;
                    }

                case "list_backups":
                    {
                        List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                        if (Directory.Exists(BackupDir))
                        {
                            string[] files = Directory.GetFiles(BackupDir, "*.json");
                            Array.Sort(files, StringComparer.Ordinal);
                            Array.Reverse(files); // mais recente primeiro
                            foreach (string f in files)
                            {
                                try
                                {
                                    Dictionary<string, object> root = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                                    int count = 0;
                                    IEnumerable entries = root["entries"] as IEnumerable;
                                    if (entries != null) foreach (object e in entries) count++;

                                    Dictionary<string, object> b = new Dictionary<string, object>();
                                    b["id"] = Path.GetFileNameWithoutExtension(f);
                                    b["created"] = root.ContainsKey("created") ? root["created"] : null;
                                    b["kind"] = root.ContainsKey("kind") ? root["kind"] : null;
                                    b["files"] = count;
                                    list.Add(b);
                                }
                                catch { }
                            }
                        }

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "backups";
                        m["backups"] = list;
                        SendTo(client, m);
                        return true;
                    }

                case "undo_tags":
                    {
                        string id = GetString(msg, "backup_id");
                        if (!IsValidBackupId(id)) { ok = false; error = "invalid_backup_id"; return true; }

                        string path = Path.Combine(BackupDir, id + ".json");
                        if (!File.Exists(path)) { ok = false; error = "backup_not_found"; return true; }

                        TagJob job = NewTagJob("undo", client, false);
                        Dictionary<string, object> root = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                        IEnumerable entries = root["entries"] as IEnumerable;
                        if (entries != null)
                        {
                            foreach (object e in entries)
                            {
                                Dictionary<string, object> entry = e as Dictionary<string, object>;
                                if (entry == null) continue;

                                JobItem item = new JobItem();
                                item.Url = Convert.ToString(entry["url"], CultureInfo.InvariantCulture);

                                Dictionary<string, object> old = entry.ContainsKey("tags") ? entry["tags"] as Dictionary<string, object> : null;
                                if (old != null)
                                {
                                    foreach (KeyValuePair<string, object> kv in old)
                                    {
                                        MetaDataType restoreField;
                                        if (TryGetField(kv.Key, out restoreField))
                                            item.Changes[kv.Key] = kv.Value == null ? "" : Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                                    }
                                }

                                if (entry.ContainsKey("cover_file") && entry["cover_file"] != null)
                                    item.CoverFile = Path.Combine(BackupDir, Path.GetFileName(Convert.ToString(entry["cover_file"], CultureInfo.InvariantCulture)));

                                job.Items.Add(item);
                            }
                        }

                        ok = StartTagJob(job, out error);
                        return true;
                    }

                case "cancel_job":
                    {
                        if (tagJob != null) tagJob.Cancelled = true;
                        return true;
                    }

                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------
        // Execução em fatias na thread de UI
        // ------------------------------------------------------------------

        private TagJob NewTagJob(string kind, ClientConnection client, bool withBackup)
        {
            TagJob job = new TagJob();
            job.Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            job.Kind = kind;
            job.Client = client;
            if (withBackup)
            {
                job.Backup = new TagBackup();
                job.Backup.Id = job.Id;
                job.Backup.Created = DateTime.Now;
            }
            return job;
        }

        private bool StartTagJob(TagJob job, out string error)
        {
            if (tagJob != null) { error = "busy"; return false; }
            if (job.Items.Count == 0) { error = "nothing_to_do"; return false; }

            tagJob = job;
            error = null;
            Log("Job " + job.Id + " (" + job.Kind + "): " + job.Items.Count + " arquivos");

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "job_started";
            m["job_id"] = job.Id;
            m["kind"] = job.Kind;
            m["total"] = job.Items.Count;
            m["backup_id"] = job.Backup != null ? job.Backup.Id : null;
            Broadcast(m);

            PostToUi(ProcessTagJobSlice);
            return true;
        }

        private void ProcessTagJobSlice()
        {
            TagJob job = tagJob;
            if (job == null) return;

            int processed = 0;
            while (job.Next < job.Items.Count && processed < TagSliceSize && !job.Cancelled)
            {
                int index = job.Next++;
                processed++;
                JobItem item = job.Items[index];
                try
                {
                    ApplyJobItem(job, item, index);
                    job.Done++;
                }
                catch (Exception ex)
                {
                    Dictionary<string, object> f = new Dictionary<string, object>();
                    f["url"] = item.Url;
                    f["error"] = ex.Message;
                    job.Failures.Add(f);
                    Log("Falha em " + item.Url + ": " + ex.Message);
                }
            }

            if (job.Backup != null) SaveBackup(job);

            Dictionary<string, object> p = new Dictionary<string, object>();
            p["type"] = "job_progress";
            p["job_id"] = job.Id;
            p["done"] = job.Next;
            p["total"] = job.Items.Count;
            Broadcast(p);

            if (job.Next < job.Items.Count && !job.Cancelled)
            {
                PostToUi(ProcessTagJobSlice); // volta ao loop de mensagens entre as fatias
                return;
            }

            tagJob = null;

            List<Dictionary<string, object>> shownFailures = job.Failures.Count > 50 ? job.Failures.GetRange(0, 50) : job.Failures;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["type"] = "job_done";
            d["job_id"] = job.Id;
            d["kind"] = job.Kind;
            d["ok_count"] = job.Done;
            d["failed_count"] = job.Failures.Count;
            d["failures"] = shownFailures;
            d["cancelled"] = job.Cancelled;
            d["backup_id"] = job.Backup != null ? job.Backup.Id : null;
            Broadcast(d);

            if (job.Backup != null) PruneBackups();
            Log("Job " + job.Id + " terminado: " + job.Done + " ok, " + job.Failures.Count + " falhas");
        }

        private void ApplyJobItem(TagJob job, JobItem item, int index)
        {
            string url = item.Url;

            // 1) Backup dos valores antigos, antes de qualquer escrita
            if (job.Backup != null)
            {
                Dictionary<string, string> oldTags = new Dictionary<string, string>();
                foreach (string field in item.Changes.Keys)
                    oldTags[field] = mbApiInterface.Library_GetFileTag(url, FieldOf(field));

                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["url"] = url;
                entry["tags"] = oldTags;

                if (job.CoverData != null)
                {
                    string coverName = BackupCurrentCover(job.Backup.Id, index, url);
                    if (coverName != null) entry["cover_file"] = coverName;
                }
                job.Backup.Entries.Add(entry);
            }

            // 2) Tags
            foreach (KeyValuePair<string, string> kv in item.Changes)
            {
                if (!mbApiInterface.Library_SetFileTag(url, FieldOf(kv.Key), kv.Value))
                    throw new Exception("set_failed:" + kv.Key);
            }

            // 3) Capa
            byte[] cover = job.CoverData;
            if (cover == null && item.CoverFile != null && File.Exists(item.CoverFile)) cover = File.ReadAllBytes(item.CoverFile);
            if (cover != null && !mbApiInterface.Library_SetArtworkEx(url, 0, cover))
                throw new Exception("cover_failed");

            // 4) Grava no arquivo
            if (!mbApiInterface.Library_CommitTagsToFile(url))
                throw new Exception("commit_failed");
        }

        // ------------------------------------------------------------------
        // Backups
        // ------------------------------------------------------------------

        private string BackupCurrentCover(string backupId, int index, string url)
        {
            try
            {
                PictureLocations locations;
                string pictureUrl;
                byte[] data;
                if (mbApiInterface.Library_GetArtworkEx(url, 0, true, out locations, out pictureUrl, out data) && data != null && data.Length > 0)
                {
                    Directory.CreateDirectory(BackupDir);
                    string name = backupId + "_" + index + ".cover";
                    File.WriteAllBytes(Path.Combine(BackupDir, name), data);
                    return name;
                }
            }
            catch (Exception ex)
            {
                Log("Backup da capa: " + ex.Message);
            }
            return null;
        }

        private void SaveBackup(TagJob job)
        {
            try
            {
                Directory.CreateDirectory(BackupDir);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["id"] = job.Backup.Id;
                root["kind"] = job.Kind;
                root["created"] = job.Backup.Created.ToString("o", CultureInfo.InvariantCulture);
                root["entries"] = job.Backup.Entries;
                File.WriteAllText(Path.Combine(BackupDir, job.Backup.Id + ".json"), json.Serialize(root));
            }
            catch (Exception ex)
            {
                Log("SaveBackup: " + ex.Message);
            }
        }

        private void PruneBackups()
        {
            try
            {
                if (!Directory.Exists(BackupDir)) return;
                string[] files = Directory.GetFiles(BackupDir, "*.json");
                if (files.Length <= MaxBackups) return;

                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - MaxBackups; i++)
                {
                    string id = Path.GetFileNameWithoutExtension(files[i]);
                    File.Delete(files[i]);
                    foreach (string cover in Directory.GetFiles(BackupDir, id + "_*.cover")) File.Delete(cover);
                }
            }
            catch (Exception ex)
            {
                Log("PruneBackups: " + ex.Message);
            }
        }

        // Só aceita ids no formato yyyyMMdd-HHmmss-fff (evita caminhos maliciosos).
        private static bool IsValidBackupId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 40) return false;
            foreach (char c in id)
            {
                if (!(c >= '0' && c <= '9') && c != '-') return false;
            }
            return true;
        }
    }
}
