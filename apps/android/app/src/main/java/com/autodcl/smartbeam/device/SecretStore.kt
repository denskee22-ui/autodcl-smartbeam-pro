package com.autodcl.smartbeam.device

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import com.autodcl.smartbeam.link.DesktopTarget
import java.security.KeyStore
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Paired workstation and device secret. The secret is encrypted with a non-exportable AES-GCM key in the
 * Android Keystore; only the ciphertext is stored in app-private preferences (excluded from backups).
 */
class SecretStore(context: Context) {
    private val prefs = context.getSharedPreferences("smartbeam_link", Context.MODE_PRIVATE)

    val deviceId: String
        get() = prefs.getString("deviceId", null) ?: ("android-" + UUID.randomUUID().toString()).also { prefs.edit().putString("deviceId", it).apply() }

    fun desktop(): DesktopTarget? {
        val host = prefs.getString("host", null) ?: return null
        val fp = prefs.getString("fp", null) ?: return null
        return DesktopTarget(host, prefs.getInt("port", 0), fp, prefs.getString("name", "") ?: "")
    }

    fun saveDesktop(t: DesktopTarget) {
        prefs.edit().putString("host", t.host).putInt("port", t.port).putString("fp", t.certSha256Hex).putString("name", t.name).apply()
    }

    fun secret(): ByteArray? {
        val ct = prefs.getString("secretCt", null) ?: return null
        val iv = prefs.getString("secretIv", null) ?: return null
        return try {
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, Base64.decode(iv, Base64.NO_WRAP)))
            c.doFinal(Base64.decode(ct, Base64.NO_WRAP))
        } catch (e: Exception) { null }   // key invalidated (e.g. device reset): the phone must pair again
    }

    fun saveSecret(secret: ByteArray) {
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, key())
        prefs.edit()
            .putString("secretCt", Base64.encodeToString(c.doFinal(secret), Base64.NO_WRAP))
            .putString("secretIv", Base64.encodeToString(c.iv, Base64.NO_WRAP))
            .apply()
    }

    fun forget() { prefs.edit().remove("host").remove("port").remove("fp").remove("name").remove("secretCt").remove("secretIv").apply() }

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
            .build())
        return gen.generateKey()
    }

    private companion object { const val ALIAS = "smartbeam_link_secret" }
}
