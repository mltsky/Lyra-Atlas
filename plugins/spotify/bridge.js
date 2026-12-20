// Spotify: what the page plays, and its buttons. Runs only on spotify.com pages; Lyra asks poll() once a second.
// poll() -> JSON text { title, artist, album, cover, pos, dur (seconds), vol (0..1, -1 unknown), muted, playing, href }
// cmd(name, value) -> toggle | play | pause | next | prev | seek (seconds) | volume (0..1)
(() => {
  if (window.__lyra) return;
  const q = s => document.querySelector(s);
  const media = () => { for (const e of document.querySelectorAll('video,audio')) if (isFinite(e.duration) && e.duration > 0) return e; return null; };
  const secs = t => { if (!t) return 0; const p = t.trim().split(':').map(Number); return p.some(isNaN) ? 0 : p.reduce((a, b) => a * 60 + b, 0); };
  const art = md => {
    if (!md || !md.artwork || !md.artwork.length) return '';
    const a = md.artwork.slice().sort((x, y) => (parseInt(y.sizes) || 0) - (parseInt(x.sizes) || 0));
    return a[0].src || '';
  };
  const click = sel => { const e = q(sel); if (e) { e.click(); return true; } return false; };
  window.__lyra = {
    poll() {
      const ms = navigator.mediaSession, md = ms && ms.metadata, m = media();
      let pos = 0, dur = 0, vol = -1, muted = false, playing = !!ms && ms.playbackState === 'playing';
      if (m) { pos = m.currentTime; dur = m.duration; vol = m.volume; muted = m.muted; if (!ms || ms.playbackState === 'none') playing = !m.paused; }
      const p = secs((q('[data-testid="playback-position"]') || {}).textContent), d = secs((q('[data-testid="playback-duration"]') || {}).textContent);
      if (d > 0) { pos = p; dur = d; }
      return JSON.stringify({ title: md ? md.title : '', artist: md ? md.artist : '', album: md ? md.album : '', cover: art(md),
        pos, dur, vol, muted, playing, href: location.href });
    },
    cmd(name, arg) {
      const ms = navigator.mediaSession, m = media(), on = !!ms && ms.playbackState === 'playing';
      const toggle = () => click('[data-testid="control-button-playpause"]');
      switch (name) {
        case 'toggle': if (!toggle() && m) { m.paused ? m.play() : m.pause(); } break;
        case 'play': if (!on) toggle(); break;
        case 'pause': if (on) toggle(); break;
        case 'next': click('[data-testid="control-button-skip-forward"]'); break;
        case 'prev': click('[data-testid="control-button-skip-back"]'); break;
        case 'seek': if (m) m.currentTime = arg; break;
        case 'volume': if (m) m.volume = Math.max(0, Math.min(1, arg)); break;
      }
    }
  };
})();
