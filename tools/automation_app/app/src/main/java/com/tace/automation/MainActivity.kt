package com.tace.automation

import android.app.ActivityManager
import android.content.Context
import android.os.Bundle
import android.os.PowerManager
import android.widget.Button
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import com.tace.automation.databinding.ActivityMainBinding
import java.io.BufferedReader
import java.io.InputStreamReader

class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)

        binding.btnDesligar.setOnClickListener { executarAutomacao() }
    }

    private fun executarAutomacao() {
        fecharApps()
        desligarTablet()
    }

    private fun fecharApps() {
        // Encerra a tarefa atual do proprio app.
        finishAndRemoveTask()

        // Tenta encerrar processos em background de outros pacotes.
        // Nota: requer android.permission.RESTART_PACKAGES (nivel assinatura),
        // portanto nao funciona em apps comuns sem root/device-owner.
        val am = getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        try {
            val pacotes = am.runningAppProcesses ?: emptyList()
            for (processo in pacotes) {
                if (processo.processName != packageName) {
                    am.killBackgroundProcesses(processo.processName)
                }
            }
        } catch (e: SecurityException) {
            // Sem permissao para matar processos de outros apps.
        }

        Toast.makeText(this, getString(R.string.msg_desligando), Toast.LENGTH_LONG).show()
    }

    private fun desligarTablet() {
        val pm = getSystemService(Context.POWER_SERVICE) as PowerManager

        // Tentativa 1: API do sistema (requer permissao SHUTDOWN - assinatura/privilegiada).
        try {
            pm.shutdown(false)
            return
        } catch (e: SecurityException) {
            // Sem permissao do sistema.
        }

        // Tentativa 2: via root (su).
        try {
            val processo = Runtime.getRuntime().exec("su -c reboot -p")
            val saida = BufferedReader(InputStreamReader(processo.inputStream)).readText()
            processo.waitFor()
            if (processo.exitValue() == 0) {
                return
            }
        } catch (e: Exception) {
            // Root nao disponível.
        }

        // Falha: informa o usuario.
        runOnUiThread {
            Toast.makeText(this, getString(R.string.msg_sem_permissao), Toast.LENGTH_LONG).show()
        }
    }
}
