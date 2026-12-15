package com.autodcl.smartbeam.link

import org.json.JSONObject
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/**
 * End-to-end interoperability with the REAL desktop link server (C#). Skipped unless SMARTBEAM_INVITE holds a pairing URI
 * from a running desktop harness (apps/android/tools/interop-harness, run by apps/android/scripts/interop-test.ps1).
 * The harness drives: capture_measurement (checks commandId + pixels), start/stop_measurement_stream, then a
 * reconnect with the stored secret followed by another capture.
 */
class LinkInteropTest {
    private class SyntheticDevice : DeviceHooks {
        override val deviceId = "android-interop"
        override val deviceModel = "JVM synthetic device"
        override val deviceName = "Interop test"
        override val appVersion = "test"
        var client: LinkClient? = null
        @Volatile var secret: ByteArray? = null
        val connected = CountDownLatch(1)
        val captures = AtomicInteger()
        val streamed = AtomicInteger()

        override fun capabilities(): JSONObject = Bodies.capabilities("synthetic", "JVM", false, 50.0, 3200.0, 1e-5, 0.5, listOf("synthetic"), 64, 48)
        override fun telemetry(): JSONObject = Bodies.telemetry(Pose(pitchDeg = 0.5, rollDeg = -0.2, rotationRateDegPerS = 0.01), 0.8, "nominal", 0.004, 100.0, 1.0, true, true, true)
        override fun onPaired(secret: ByteArray) { this.secret = secret }
        override fun onState(state: LinkClient.State, detail: String) { println("link: $state  $detail"); if (state == LinkClient.State.CONNECTED) connected.countDown() }

        fun frame(commandId: String?): Boolean {
            val w = 64; val h = 48
            val px = ByteArray(w * h) { i -> ((i % w) * 4).toByte() } // horizontal ramp: pixel x = 4·x / 255
            val hdr = Bodies.frame("measurement", "gray8_srgb", w, h, 0.004, 100.0, false, 1.0, true, true, true, Pose(pitchDeg = 0.5),
                doubleArrayOf(50.0, 50.0, 31.5, 23.5), System.nanoTime(), commandId)
            return client!!.sendFrame(hdr, px)
        }

        override fun onCommand(name: String, args: JSONObject?, commandId: String?, reply: (Boolean, String?) -> Unit) {
            println("command: $name ${args ?: ""} id=$commandId")
            when (name) {
                "capture_measurement" -> { val ok = frame(commandId); captures.incrementAndGet(); reply(ok, "synthetic") }
                "start_measurement_stream" -> { reply(true, null); repeat(3) { if (frame(null)) streamed.incrementAndGet() } }
                "stop_measurement_stream" -> reply(true, null)
                else -> reply(false, "unsupported")
            }
        }
    }

    @Test fun pairs_streams_captures_and_reconnects_with_the_desktop_server() {
        val uri = System.getenv("SMARTBEAM_INVITE")
        assumeTrue("Set SMARTBEAM_INVITE (see apps/android/scripts/interop-test.ps1) to run against the desktop.", !uri.isNullOrBlank())
        val inv = PairingInvite.parse(uri!!)
        val target = DesktopTarget(inv.host, inv.port, inv.certSha256Hex, inv.desktopName)

        // 1) Pair with the one-time token, then let the harness capture and stream.
        val dev = SyntheticDevice()
        dev.client = LinkClient(target, null, inv.token, dev).also { it.start() }
        assertTrue("connected after pairing", dev.connected.await(20, TimeUnit.SECONDS))
        assertTrue("secret issued", dev.secret != null)
        val deadline = System.currentTimeMillis() + 30_000
        while ((dev.captures.get() < 1 || dev.streamed.get() < 3) && System.currentTimeMillis() < deadline) Thread.sleep(100)
        assertTrue("capture answered", dev.captures.get() >= 1)
        assertTrue("stream frames sent", dev.streamed.get() >= 3)
        Thread.sleep(500)
        dev.client!!.stop()

        // 2) Reconnect with the stored secret (no token) and answer one more capture.
        val again = SyntheticDevice().also { it.secret = dev.secret }
        again.client = LinkClient(target, dev.secret, null, again).also { it.start() }
        assertTrue("reconnected with stored secret", again.connected.await(20, TimeUnit.SECONDS))
        val d2 = System.currentTimeMillis() + 30_000
        while (again.captures.get() < 1 && System.currentTimeMillis() < d2) Thread.sleep(100)
        assertTrue("capture after reconnect", again.captures.get() >= 1)
        assertTrue("no messages rejected by the device", again.client!!.messagesRejected == 0L && dev.client!!.messagesRejected == 0L)
        Thread.sleep(500)
        again.client!!.stop()
    }
}
