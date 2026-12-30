package com.jadwalak.jadwalak

import android.app.Activity
import android.content.Intent
import android.provider.OpenableColumns
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel
import java.io.ByteArrayOutputStream

class MainActivity : FlutterActivity() {
    private val channelName = "com.drvotech.jadwalak/xlsx"
    private val pickCode = 6181
    private val saveCode = 6182
    private val xlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    private val maxImportBytes = 5 * 1024 * 1024
    private var pending: MethodChannel.Result? = null
    private var pendingBytes: ByteArray? = null

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, channelName)
            .setMethodCallHandler { call, result ->
                if (pending != null) {
                    result.error("BUSY", "يوجد اختيار ملف قيد التنفيذ", null)
                    return@setMethodCallHandler
                }
                try {
                    when (call.method) {
                        "pick" -> {
                            pending = result
                            val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                                addCategory(Intent.CATEGORY_OPENABLE)
                                type = "*/*"
                            }
                            startActivityForResult(intent, pickCode)
                        }
                        "save" -> {
                            val bytes = call.argument<ByteArray>("bytes")
                            val name = call.argument<String>("fileName")
                            if (bytes == null || name.isNullOrBlank()) {
                                result.error("INVALID_FILE", "ملف غير صالح", null)
                                return@setMethodCallHandler
                            }
                            pending = result
                            pendingBytes = bytes
                            val intent = Intent(Intent.ACTION_CREATE_DOCUMENT).apply {
                                addCategory(Intent.CATEGORY_OPENABLE)
                                type = xlsxMime
                                putExtra(Intent.EXTRA_TITLE, name)
                            }
                            startActivityForResult(intent, saveCode)
                        }
                        else -> result.notImplemented()
                    }
                } catch (e: Exception) {
                    pending = null
                    pendingBytes = null
                    result.error("FILE_ERROR", "تعذر فتح مدير الملفات", null)
                }
            }
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != pickCode && requestCode != saveCode) return
        val result = pending ?: return
        val bytesToSave = pendingBytes
        pending = null
        pendingBytes = null
        val uri = data?.data
        if (resultCode != Activity.RESULT_OK || uri == null) {
            result.success(if (requestCode == saveCode) false else null)
            return
        }
        Thread {
            try {
                if (requestCode == pickCode) {
                    val name = contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use {
                        if (it.moveToFirst()) it.getString(0) else null
                    } ?: "import.xlsx"
                    require(name.endsWith(".xlsx", ignoreCase = true)) { "اختر ملف XLSX" }
                    val bytes = contentResolver.openInputStream(uri)?.use { input ->
                        val output = ByteArrayOutputStream()
                        val buffer = ByteArray(8192)
                        var total = 0
                        while (true) {
                            val count = input.read(buffer)
                            if (count < 0) break
                            total += count
                            require(total <= maxImportBytes) { "حجم الملف أكبر من 5 MB" }
                            output.write(buffer, 0, count)
                        }
                        output.toByteArray()
                    } ?: throw IllegalStateException("تعذر قراءة الملف")
                    runOnUiThread { result.success(mapOf("fileName" to name, "bytes" to bytes)) }
                } else {
                    val bytes = bytesToSave ?: throw IllegalStateException("لا يوجد ملف للحفظ")
                    contentResolver.openOutputStream(uri, "w")?.use { it.write(bytes) }
                        ?: throw IllegalStateException("تعذر حفظ الملف")
                    runOnUiThread { result.success(true) }
                }
            } catch (e: Exception) {
                runOnUiThread { result.error("FILE_ERROR", e.message ?: "تعذر التعامل مع الملف", null) }
            }
        }.start()
    }
}
