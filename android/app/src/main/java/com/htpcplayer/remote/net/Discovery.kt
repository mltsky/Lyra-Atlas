package com.htpcplayer.remote.net

import android.content.Context
import android.net.wifi.WifiManager
import android.os.SystemClock
import com.htpcplayer.remote.data.FoundPc
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketTimeoutException

/** Finds the PCs with the phone remote on: a UDP broadcast on the home network, answered by each PC (port 8978). */
object Discovery {
    private const val PORT = 8978
    private const val ASK = "HTPC-PLAYER-DISCOVER"

    suspend fun scan(context: Context, timeoutMs: Long = 2500): List<FoundPc> = withContext(Dispatchers.IO) {
        val wifi = context.applicationContext.getSystemService(WifiManager::class.java)
        val lock = runCatching { wifi?.createMulticastLock("htpc-remote-discovery") }.getOrNull()
        try {
            lock?.setReferenceCounted(false)
            runCatching { lock?.acquire() }
            DatagramSocket().use { socket ->
                socket.broadcast = true
                socket.soTimeout = 300
                val ask = ASK.toByteArray(Charsets.US_ASCII)
                val targets = (broadcastAddresses() + InetAddress.getByName("255.255.255.255")).distinct()
                fun send() {
                    for (t in targets) runCatching { socket.send(DatagramPacket(ask, ask.size, t, PORT)) }
                }
                send()
                val found = LinkedHashMap<String, FoundPc>()
                val buffer = ByteArray(4096)
                val end = SystemClock.elapsedRealtime() + timeoutMs
                var sentAgain = false
                while (SystemClock.elapsedRealtime() < end) {
                    if (!sentAgain && SystemClock.elapsedRealtime() > end - timeoutMs / 2) {
                        send()   // once more, for a packet lost on Wi-Fi
                        sentAgain = true
                    }
                    val packet = DatagramPacket(buffer, buffer.size)
                    try {
                        socket.receive(packet)
                    } catch (e: SocketTimeoutException) {
                        continue
                    }
                    val o = runCatching { JSONObject(String(packet.data, 0, packet.length, Charsets.UTF_8)) }.getOrNull() ?: continue
                    if (o.optString("app") != "htpc-player") continue
                    val host = packet.address?.hostAddress ?: continue
                    found[host] = FoundPc(
                        host = host,
                        port = o.optInt("port", 8977),
                        name = o.optString("name").ifEmpty { host },
                        version = o.optString("version"),
                        pairing = o.optBoolean("pairing"),
                    )
                }
                found.values.toList()
            }
        } catch (e: Exception) {
            emptyList()
        } finally {
            runCatching { lock?.release() }
        }
    }

    /** Each network's own broadcast address (192.168.1.255…): some routers drop 255.255.255.255. */
    private fun broadcastAddresses(): List<InetAddress> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback }
            .flatMap { nic -> nic.interfaceAddresses.mapNotNull { it.broadcast } }
    }.getOrDefault(emptyList())
}
