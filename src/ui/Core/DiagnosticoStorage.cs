using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TACEUI.Core
{
    /// <summary>
    /// Armazena os registros do modulo Diagnostico por aparelho.
    ///
    /// Layout:
    ///   logs/diagnosticos/&lt;Nome&gt; - SN &lt;serial&gt; - MAC &lt;mac&gt;/
    ///       perfil.txt                — ultima identificacao completa do aparelho
    ///       historico_testes.csv      — todos os testes executados (append)
    ///       estado_atual.txt          — matriz atual dos 12 testes
    ///       sessoes/                  — relatorio de cada execucao (completa/individual)
    ///       console/                  — exportacoes do console ADB do aparelho
    /// </summary>
    public static class DiagnosticoStorage
    {
        private static readonly object Sync = new object();
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string BaseDirectory =>
            Path.Combine(PathHelper.GetRootDirectory(), "logs", "diagnosticos");

        public sealed class DeviceFolder
        {
            public string Nome { get; set; } = "Dispositivo";
            public string Serial { get; set; } = "SEM-SERIAL";
            public string MAC { get; set; } = "NAO-LIDO";
            public string Pasta { get; set; } = string.Empty;
        }

        /// <summary>
        /// Cria (ou reutiliza) a pasta do aparelho, identificada por nome, serial e MAC,
        /// e grava/atualiza o perfil do dispositivo quando informado.
        /// </summary>
        public static DeviceFolder AbrirPastaAparelho(string? nome, string? serial, string? mac, string? perfil)
        {
            var d = new DeviceFolder
            {
                Nome = LimparNome(nome, "Dispositivo"),
                Serial = LimparIdentificador(serial, "SEM-SERIAL"),
                MAC = LimparIdentificador(mac, "NAO-LIDO")
            };

            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(BaseDirectory);

                    string serialTag = " - SN " + d.Serial + " - MAC ";
                    string folderName = $"{d.Nome}{serialTag}{d.MAC}";
                    string alvo = Path.Combine(BaseDirectory, folderName);

                    // Reaproveita pasta ja existente do mesmo aparelho (serial e identificador estavel)
                    string? existente = null;
                    try
                    {
                        existente = Directory.GetDirectories(BaseDirectory)
                            .FirstOrDefault(dir =>
                            {
                                string n = Path.GetFileName(dir);
                                return n.IndexOf(" - SN " + d.Serial + " - MAC ", StringComparison.OrdinalIgnoreCase) >= 0
                                       || n.Equals(" - SN " + d.Serial, StringComparison.OrdinalIgnoreCase)
                                       || n.EndsWith(" - SN " + d.Serial, StringComparison.OrdinalIgnoreCase);
                            });
                    }
                    catch { }

                    if (existente != null)
                    {
                        string nomeAtual = Path.GetFileName(existente);
                        if (!string.Equals(nomeAtual, folderName, StringComparison.OrdinalIgnoreCase)
                            && !Directory.Exists(alvo))
                        {
                            try { Directory.Move(existente, alvo); }
                            catch { alvo = existente; }
                        }
                        else if (Directory.Exists(existente))
                        {
                            alvo = existente;
                        }
                    }

                    Directory.CreateDirectory(alvo);
                    d.Pasta = alvo;

                    if (!string.IsNullOrWhiteSpace(perfil))
                    {
                        File.WriteAllText(Path.Combine(alvo, "perfil.txt"), perfil, new UTF8Encoding(false));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] AbrirPastaAparelho: " + ex.Message);
            }

            return d;
        }

        /// <summary>Acrescenta um teste executado ao historico CSV do aparelho.</summary>
        public static void RegistrarTeste(DeviceFolder? d, string execucaoId, string tipo,
            string teste, string status, string? detalhe, double duracaoMs)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Pasta)) return;
            try
            {
                lock (Sync)
                {
                    string csv = Path.Combine(d.Pasta, "historico_testes.csv");
                    bool novo = !File.Exists(csv);
                    var sb = new StringBuilder();
                    if (novo)
                        sb.AppendLine("DataHora;Execucao;Tipo;Aparelho;Serial;MAC;Teste;Status;DuracaoMs;Detalhe");
                    string data = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv);
                    string dur = duracaoMs >= 0 ? ((long)Math.Round(duracaoMs)).ToString(Inv) : string.Empty;
                    sb.AppendLine(string.Join(";",
                        Csv(data), Csv(execucaoId), Csv(tipo), Csv(d.Nome), Csv(d.Serial), Csv(d.MAC),
                        Csv(teste), Csv(status), Csv(dur), Csv(detalhe)));
                    File.AppendAllText(csv, sb.ToString(), novo ? new UTF8Encoding(true) : new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] RegistrarTeste: " + ex.Message);
            }
        }

        /// <summary>Grava o relatorio de uma execucao (completa ou individual) do aparelho.</summary>
        public static string SalvarSessao(DeviceFolder? d, string execucaoId, string tipo, string conteudo)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Pasta)) return string.Empty;
            try
            {
                lock (Sync)
                {
                    string dir = Path.Combine(d.Pasta, "sessoes");
                    Directory.CreateDirectory(dir);
                    string agora = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", Inv);
                    string tipoSeguro = LimparIdentificador(tipo, "sessao").ToLowerInvariant();
                    string baseName = $"{agora}_{tipoSeguro}_{LimparIdentificador(execucaoId, "exec")}";
                    string path = Path.Combine(dir, baseName + ".txt");
                    int sufixo = 2;
                    while (File.Exists(path))
                    {
                        path = Path.Combine(dir, baseName + "_" + sufixo.ToString(Inv) + ".txt");
                        sufixo++;
                    }
                    File.WriteAllText(path, conteudo ?? string.Empty, new UTF8Encoding(false));
                    return path;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] SalvarSessao: " + ex.Message);
                return string.Empty;
            }
        }

        /// <summary>Atualiza o arquivo com a matriz atual dos testes do aparelho.</summary>
        public static void SalvarEstadoAtual(DeviceFolder? d, IEnumerable<(int Numero, string Nome, string Status, string Detalhe)> resultados)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Pasta)) return;
            try
            {
                lock (Sync)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("TACE - Estado Atual do Diagnostico");
                    sb.AppendLine("Aparelho : " + d.Nome);
                    sb.AppendLine("Serial   : " + d.Serial);
                    sb.AppendLine("MAC      : " + d.MAC);
                    sb.AppendLine("Atualizado em : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
                    sb.AppendLine(new string('-', 64));
                    int passou = 0, pendente = 0, falha = 0;
                    foreach (var r in resultados)
                    {
                        if (r.Status == "PASSOU") passou++;
                        else if (r.Status == "PENDENTE" || r.Status == "NÃO FEITO") pendente++;
                        else if (r.Status == "FALHA" || r.Status == "ERRO") falha++;
                        string det = string.IsNullOrWhiteSpace(r.Detalhe) ? string.Empty : " — " + r.Detalhe;
                        sb.AppendLine($"[{r.Status}] {r.Numero:00}. {r.Nome}{det}");
                    }
                    sb.AppendLine(new string('-', 64));
                    sb.AppendLine($"Resumo: {passou} PASSOU | {pendente} PENDENTE/NÃO FEITO | {falha} FALHA/ERRO");
                    File.WriteAllText(Path.Combine(d.Pasta, "estado_atual.txt"), sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] SalvarEstadoAtual: " + ex.Message);
            }
        }

        /// <summary>
        /// Exporta o console: na pasta do aparelho quando houver um selecionado,
        /// ou em logs/diagnostico_&lt;timestamp&gt;.txt caso contrario.
        /// </summary>
        public static string SalvarConsole(DeviceFolder? d, string conteudo)
        {
            try
            {
                string path;
                if (d != null && !string.IsNullOrWhiteSpace(d.Pasta))
                {
                    lock (Sync)
                    {
                        string dir = Path.Combine(d.Pasta, "console");
                        Directory.CreateDirectory(dir);
                        path = Path.Combine(dir, "console_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", Inv) + ".txt");
                        int sufixo = 2;
                        while (File.Exists(path))
                        {
                            path = Path.Combine(dir, "console_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", Inv) + "_" + sufixo.ToString(Inv) + ".txt");
                            sufixo++;
                        }
                        File.WriteAllText(path, conteudo ?? string.Empty, new UTF8Encoding(false));
                    }
                }
                else
                {
                    string dir = Path.Combine(PathHelper.GetRootDirectory(), "logs");
                    Directory.CreateDirectory(dir);
                    path = Path.Combine(dir, "diagnostico_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv) + ".txt");
                    File.WriteAllText(path, conteudo ?? string.Empty, new UTF8Encoding(false));
                }
                return path;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] SalvarConsole: " + ex.Message);
                return string.Empty;
            }
        }

        /// <summary>Le as ultimas linhas do historico de testes do aparelho.</summary>
        public static List<string> LerHistoricoRecente(DeviceFolder? d, int maxLinhas = 40)
        {
            var linhas = new List<string>();
            if (d == null || string.IsNullOrWhiteSpace(d.Pasta)) return linhas;
            try
            {
                string csv = Path.Combine(d.Pasta, "historico_testes.csv");
                if (!File.Exists(csv)) return linhas;
                lock (Sync)
                {
                    using var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(fs, Encoding.UTF8);
                    var todas = new List<string>();
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!string.IsNullOrWhiteSpace(line)) todas.Add(line);
                    }
                    int inicio = Math.Max(0, todas.Count - Math.Max(1, maxLinhas));
                    for (int i = inicio; i < todas.Count; i++) linhas.Add(todas[i]);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] LerHistoricoRecente: " + ex.Message);
            }
            return linhas;
        }

        /// <summary>Abre no Explorer a pasta do aparelho (ou a raiz de diagnosticos).</summary>
        public static void AbrirPasta(DeviceFolder? d)
        {
            string dir = d != null && !string.IsNullOrWhiteSpace(d.Pasta) ? d.Pasta : BaseDirectory;
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoStorage] AbrirPasta: " + ex.Message);
            }
        }

        public static string CaminhoPasta(DeviceFolder? d) =>
            d != null && !string.IsNullOrWhiteSpace(d.Pasta) ? d.Pasta : BaseDirectory;

        // ------------------------------------------------------------------
        // Sanitizacao / CSV
        // ------------------------------------------------------------------
        private static string LimparNome(string? value, string fallback)
        {
            string v = (value ?? string.Empty).Trim();
            if (v.Length == 0 || v == "—" || v == "-" || v.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                return fallback;
            v = PathHelper.RemoveAccents(v);
            v = PathHelper.SanitizeFolderName(v);
            while (v.Contains("  ")) v = v.Replace("  ", " ");
            v = v.Trim(' ', '.', '_');
            if (v.Length > 70) v = v.Substring(0, 70).Trim(' ', '.', '_');
            return v.Length == 0 ? fallback : v;
        }

        private static string LimparIdentificador(string? value, string fallback)
        {
            string v = (value ?? string.Empty).Trim();
            if (v.Length == 0 || v == "—" || v == "-" || v.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                return fallback;
            v = PathHelper.RemoveAccents(v);
            v = v.Replace(':', '-').Replace(' ', '-').Replace('/', '-').Replace('\\', '-');
            v = PathHelper.SanitizeFolderName(v);
            v = v.Trim('-', '.', '_');
            if (v.Length > 40) v = v.Substring(0, 40).Trim('-', '.', '_');
            return v.Length == 0 ? fallback : v;
        }

        private static string Csv(string? value)
        {
            string v = (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (v.Contains(';') || v.Contains('"'))
                return "\"" + v.Replace("\"", "\"\"") + "\"";
            return v;
        }
    }
}
