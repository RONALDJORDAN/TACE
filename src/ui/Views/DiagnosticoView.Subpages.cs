using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using TACEUI.Core;

namespace TACEUI.Views
{
    public partial class DiagnosticoView
    {
        private const string PageDashboard = "dashboard";
        private string _activePage = PageDashboard;
        private bool _loadingSubpage;

        private readonly ObservableCollection<InfoItem> _pageInfo = new();
        private readonly ObservableCollection<string> _pageApps = new();
        private readonly List<string> _allApps = new();
        private readonly List<string> _logcatRawLines = new();
        private readonly List<string> _logcatFilteredLines = new();
        private readonly List<string> _termHistory = new();
        private int _termHistoryIndex = -1;
        private readonly StringBuilder _pageTerminalBuffer = new();

        private bool _cfgAutoRefresh = true;
        private bool _cfgConfirmReboot = true;

        private const string SemDispositivo = "Nenhum dispositivo conectado. Conecte um tablet via USB e autorize o ADB.";
        private static readonly CultureInfo PageInv = CultureInfo.InvariantCulture;

        /// <summary>Inicializa as coleções, preferências e estado inicial das subpáginas.</summary>
        private void InicializarSubpaginas()
        {
            ListPageInfo.ItemsSource = _pageInfo;
            ListPageApps.ItemsSource = _pageApps;
            SetPageInfoPlaceholders();
            AtualizarCabecalhoPagina();
        }

        private void SetPageInfoPlaceholders()
        {
            _pageInfo.Clear();
            foreach (var label in InfoLabels)
                _pageInfo.Add(new InfoItem { Label = label, Value = "—" });
        }

        private void AtualizarCabecalhoPagina()
        {
            var sel = _selected;
            TxtPageDevice.Text = sel != null
                ? $"Dispositivo: {sel.Modelo} ({sel.Serial})"
                : "Nenhum dispositivo conectado";
            TxtPageDevice.ToolTip = TxtPageDevice.Text;
        }

        // ------------------------------------------------------------------
        // Navegação entre Dashboard e subpáginas
        // ------------------------------------------------------------------
        private void MostrarDashboard()
        {
            _activePage = PageDashboard;
            PageHost.Visibility = Visibility.Collapsed;
            GridDashboardCentral.Visibility = Visibility.Visible;
            GridDashboardFooter.Visibility = Visibility.Visible;
            UpdateSidebarHighlight(BtnSidebarDashboard);
        }

        private void MostrarPagina(string tag)
        {
            Border? page = null;
            string title = string.Empty;
            string subtitle = string.Empty;
            switch (tag)
            {
                case "info":
                    page = PageInfo;
                    title = "Informações do Dispositivo";
                    subtitle = "Identificação completa, hardware, build e rede do aparelho";
                    break;
                case "bateria":
                    page = PageBattery;
                    title = "Diagnóstico de Bateria";
                    subtitle = "Nível, saúde, tensão, temperatura e ciclos de carga";
                    break;
                case "performance":
                    page = PagePerformance;
                    title = "Monitor de CPU & Memória";
                    subtitle = "Uso atual de CPU, RAM, GPU, temperatura e carga do sistema";
                    break;
                case "storage":
                    page = PageStorage;
                    title = "Armazenamento & Arquivos";
                    subtitle = "Partições, espaço livre, listagem de arquivos e teste de velocidade";
                    break;
                case "tela":
                    page = PageScreen;
                    title = "Testes de Tela & Sensores";
                    subtitle = "Resolução, densidade, touchscreen, sensores, GPS, vibração e conectividade";
                    break;
                case "apps":
                    page = PageApps;
                    title = "Gerenciador de Apps";
                    subtitle = "Aplicativos instalados: terceiros, sistema ou todos, com busca e detalhes";
                    break;
                case "terminal":
                    page = PageTerminal;
                    title = "Terminal & Shell ADB";
                    subtitle = "Execute comandos shell diretamente no aparelho selecionado";
                    break;
                case "logcat":
                    page = PageLogcat;
                    title = "Analisador de Logcat";
                    subtitle = "Filtre o logcat por nível e texto, com contagem e exportação";
                    break;
                case "relatorios":
                    page = PageReports;
                    title = "Relatórios de Diagnóstico";
                    subtitle = "Histórico, sessões e arquivos salvos na pasta do aparelho";
                    break;
                case "ferramentas":
                    page = PageTools;
                    title = "Ferramentas & Utilitários";
                    subtitle = "Consultas rápidas de USB, rede, tela, build, sensores, memória e energia";
                    break;
                default:
                    MostrarDashboard();
                    return;
            }

            foreach (var p in new[] { PageInfo, PageBattery, PagePerformance, PageStorage, PageScreen, PageApps, PageTerminal, PageLogcat, PageReports, PageTools })
                p.Visibility = Visibility.Collapsed;
            if (page != null) page.Visibility = Visibility.Visible;

            TxtPageTitle.Text = title;
            TxtPageSubtitle.Text = subtitle;
            _activePage = tag;
            GridDashboardCentral.Visibility = Visibility.Collapsed;
            GridDashboardFooter.Visibility = Visibility.Collapsed;
            PageHost.Visibility = Visibility.Visible;
            AtualizarCabecalhoPagina();
        }

        private async Task AbrirPaginaSidebarAsync(Button btn)
        {
            string tag = btn.Tag as string ?? PageDashboard;
            UpdateSidebarHighlight(btn);
            if (tag == PageDashboard)
            {
                MostrarDashboard();
                if (_cfgAutoRefresh) _perfTimer.Start();
                _ = AtualizarPerformanceAsync();
                return;
            }

            MostrarPagina(tag);
            try
            {
                await RecarregarPaginaAtivaAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoView] AbrirPaginaSidebarAsync: " + ex.Message);
                TxtPageSubtitle.Text = "Falha ao carregar a página: " + ex.Message;
            }
        }

        private async Task RecarregarPaginaAtivaAsync()
        {
            if (_activePage == PageDashboard || _loadingSubpage) return;
            _loadingSubpage = true;
            try
            {
                switch (_activePage)
                {
                    case "info": await CarregarPaginaInfoAsync(); break;
                    case "bateria": await CarregarPaginaBateriaAsync(); break;
                    case "performance": await CarregarPaginaPerformanceAsync(); break;
                    case "storage": await CarregarPaginaStorageAsync(); break;
                    case "tela": await CarregarPaginaScreenAsync(); break;
                    case "apps": await CarregarPaginaAppsAsync(); break;
                    case "terminal": GarantirBoasVindasTerminal(); break;
                    case "logcat": await CarregarPaginaLogcatAsync(); break;
                    case "relatorios": CarregarPaginaReports(); break;
                    case "ferramentas":
                        if (string.IsNullOrWhiteSpace(TxtPageToolsOut.Text) || TxtPageToolsOut.Text == "—")
                            TxtPageToolsOut.Text = "Selecione uma ferramenta acima para executar o comando ADB correspondente no aparelho.";
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoView] RecarregarPaginaAtivaAsync: " + ex.Message);
                TxtPageSubtitle.Text = "Falha ao atualizar a página: " + ex.Message;
            }
            finally
            {
                _loadingSubpage = false;
            }
        }

        private void BtnPageBack_Click(object sender, RoutedEventArgs e)
        {
            MostrarDashboard();
            if (_cfgAutoRefresh) _perfTimer.Start();
            _ = AtualizarPerformanceAsync();
        }

        // ------------------------------------------------------------------
        // Helpers das subpáginas
        // ------------------------------------------------------------------
        private async Task<string> ExecutarShellAsync(string command, int maxLen = 16384)
        {
            var sel = _selected;
            if (sel == null) return string.Empty;
            string serial = sel.Serial;
            try
            {
                return await Task.Run(() => RunShell(serial, command, maxLen));
            }
            catch
            {
                return string.Empty;
            }
        }

        private string SalvarTextoNoAparelho(string prefixo, string conteudo)
        {
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", PageInv);
            string nome = prefixo + "_" + ts + ".txt";
            try
            {
                var sel = _selected;
                if (sel != null)
                {
                    var folder = ObterOuCriarPastaAparelho(sel);
                    if (!string.IsNullOrWhiteSpace(folder.Pasta))
                    {
                        Directory.CreateDirectory(folder.Pasta);
                        string path = Path.Combine(folder.Pasta, nome);
                        File.WriteAllText(path, conteudo ?? string.Empty, new UTF8Encoding(false));
                        return path;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoView] SalvarTextoNoAparelho(aparelho): " + ex.Message);
            }

            try
            {
                string dir = Path.Combine(PathHelper.GetRootDirectory(), "logs");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, nome);
                File.WriteAllText(path, conteudo ?? string.Empty, new UTF8Encoding(false));
                return path;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[DiagnosticoView] SalvarTextoNoAparelho: " + ex.Message);
                return string.Empty;
            }
        }

        private static string PrimeiraLinha(string text)
        {
            foreach (var raw in (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = raw.Trim();
                if (t.Length > 0) return t;
            }
            return string.Empty;
        }

        private async Task ExecutarTesteNaPaginaAsync(int index, Button? button, Action<string> setOutput, Action<string>? setStatus = null)
        {
            if (_isRunning)
            {
                setOutput("Já existe um diagnóstico completo em execução. Aguarde ou pare os testes no Dashboard.");
                return;
            }
            var sel = _selected;
            if (sel == null)
            {
                setOutput(SemDispositivo);
                return;
            }
            if (button != null) button.IsEnabled = false;
            try
            {
                string result = await ExecutarTesteIndividualAsync(index);
                setOutput(result);
                setStatus?.Invoke("Teste registrado no histórico e nas sessões do aparelho.");
                AtualizarCabecalhoPagina();
            }
            catch (Exception ex)
            {
                setOutput("Falha ao executar o teste: " + ex.Message);
            }
            finally
            {
                if (button != null) button.IsEnabled = true;
            }
        }

        private async Task<string> ExecutarTesteIndividualAsync(int index)
        {
            var sel = _selected!;
            string serial = sel.Serial;
            string usb = sel.USBPort ?? string.Empty;
            var folder = ObterOuCriarPastaAparelho(sel);
            string execId = "IND-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", PageInv) + "-" + (index + 1).ToString("00", PageInv);
            var sw = Stopwatch.StartNew();
            TestResult r;
            try { r = await Task.Run(() => ExecuteTest(index, serial, usb)); }
            catch (Exception ex) { r = MakeErroResult(index, ex); }
            sw.Stop();

            var item = new ExecucaoItem
            {
                Numero = index + 1,
                Nome = r.Nome,
                Status = r.Status,
                Detalhe = r.Detalhe,
                DuracaoMs = sw.Elapsed.TotalMilliseconds
            };
            DiagnosticoStorage.RegistrarTeste(folder, execId, "INDIVIDUAL", r.Nome, r.Status, r.Detalhe, item.DuracaoMs);
            DiagnosticoStorage.SalvarSessao(folder, execId, "teste_" + (index + 1).ToString("00", PageInv),
                MontarRelatorioIndividual(sel, folder, execId, "TESTE INDIVIDUAL — " + r.Nome, item, r.Saida));

            var existing = _results.FirstOrDefault(x => x.Nome == TestNames[index]);
            if (existing != null) CopyResult(existing, r);
            else _results.Add(r);

            if (_selected != null && _selected.Serial == serial)
            {
                _deviceFolder = folder;
                _deviceFolderSerial = serial;
                DiagnosticoStorage.SalvarEstadoAtual(folder, ColetarEstadoAtual());
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[{r.Status}] {r.Nome}" + (string.IsNullOrWhiteSpace(r.DetalheCurto) ? string.Empty : $" — {r.DetalheCurto}"));
            sb.AppendLine("Duração: " + item.DuracaoMs.ToString("0", PageInv) + " ms");
            sb.AppendLine("Detalhe: " + ValorOuTraco(r.Detalhe));
            sb.AppendLine("Execução: " + execId + " | Pasta: " + ValorOuTraco(folder.Pasta));
            sb.AppendLine(new string('-', 64));
            sb.AppendLine(string.IsNullOrWhiteSpace(r.Saida) ? "(sem saída)" : r.Saida);
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // Página: Informações do Dispositivo
        // ------------------------------------------------------------------
        private async Task CarregarPaginaInfoAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                SetPageInfoPlaceholders();
                return;
            }
            string serial = sel.Serial;
            List<InfoItem> rows = await Task.Run(() =>
            {
                var snap = ColetarSnapshot(sel);
                var list = snap.Info.ToList();
                string kernel = RunShell(serial, "uname -a", 512).Trim();
                string uptime = RunShell(serial, "uptime", 256).Trim();
                string ip = ParseWifiIp(RunShell(serial, "ip addr show wlan0 2>/dev/null", 2048));
                list.Add(new InfoItem { Label = "Identificador do Build", Value = ValorOuTraco(GetProp(serial, "ro.build.display.id")) });
                list.Add(new InfoItem { Label = "Fingerprint", Value = ValorOuTraco(GetProp(serial, "ro.build.fingerprint")) });
                list.Add(new InfoItem { Label = "Arquitetura (ABI)", Value = ValorOuTraco(GetProp(serial, "ro.product.cpu.abi")) });
                list.Add(new InfoItem { Label = "Bootloader", Value = ValorOuTraco(GetProp(serial, "ro.bootloader")) });
                list.Add(new InfoItem { Label = "Tipo de Build", Value = ValorOuTraco(GetProp(serial, "ro.build.type")) });
                list.Add(new InfoItem { Label = "Plataforma / Board", Value = ValorOuTraco(string.Join(" / ", new[] { GetProp(serial, "ro.board.platform"), GetProp(serial, "ro.product.board") }.Where(x => !string.IsNullOrWhiteSpace(x)))) });
                list.Add(new InfoItem { Label = "Kernel", Value = ValorOuTraco(Truncate(kernel, 180)) });
                list.Add(new InfoItem { Label = "Uptime", Value = ValorOuTraco(uptime) });
                list.Add(new InfoItem { Label = "Endereço IP (Wi-Fi)", Value = ValorOuTraco(ip) });
                return list;
            });

            if (_selected == null || _selected.Serial != serial)
            {
                SetPageInfoPlaceholders();
                return;
            }
            _pageInfo.Clear();
            foreach (var item in rows) _pageInfo.Add(item);
        }

        private string MontarTextoInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("TACE - Informações do Dispositivo");
            sb.AppendLine("Gerado em: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", PageInv));
            if (_selected != null)
            {
                sb.AppendLine("Aparelho : " + _selected.Modelo);
                sb.AppendLine("Serial   : " + _selected.Serial);
            }
            sb.AppendLine(new string('-', 64));
            foreach (var item in _pageInfo)
                sb.AppendLine($"{item.Label}: {item.Value}");
            return sb.ToString();
        }

        private async void BtnPageInfoRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private void BtnPageInfoCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(MontarTextoInfo());
                MessageBox.Show("Informações do dispositivo copiadas para a área de transferência.", "Copiar", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Falha ao copiar: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnPageInfoExport_Click(object sender, RoutedEventArgs e)
        {
            string path = SalvarTextoNoAparelho("informacoes", MontarTextoInfo());
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível salvar as informações.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Informações salvas em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Diagnóstico de Bateria
        // ------------------------------------------------------------------
        private static string MapBatteryStatus(string code) => code switch
        {
            "1" => "Desconhecido",
            "2" => "Carregando",
            "3" => "Descarregando",
            "4" => "Não carregando",
            "5" => "Cheia",
            _ => string.IsNullOrEmpty(code) ? "—" : $"Código {code}"
        };

        private async Task CarregarPaginaBateriaAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                TxtPageBatterySummary.Text = "Nenhum dispositivo conectado";
                TxtPageBatteryStatus.Text = SemDispositivo;
                TxtPageBatteryRaw.Text = string.Empty;
                return;
            }
            string serial = sel.Serial;
            TxtPageBatteryStatus.Text = "Lendo bateria via ADB...";
            var data = await Task.Run(() =>
            {
                string raw = RunShell(serial, "dumpsys battery", 4096);
                string cyc = RunShell(serial, "cat /sys/class/power_supply/battery/cycle_count 2>/dev/null", 128).Trim();
                return (raw, cyc);
            });
            if (_selected == null || _selected.Serial != serial) return;

            string rawOut = data.raw ?? string.Empty;
            string level = ExtractValue(rawOut, "level:");
            string status = ExtractValue(rawOut, "status:");
            string health = ExtractValue(rawOut, "health:");
            string voltage = ExtractValue(rawOut, "voltage:");
            string temp = ExtractValue(rawOut, "temperature:");
            string present = ExtractValue(rawOut, "present:");
            string ac = ExtractValue(rawOut, "AC powered:");
            string usb = ExtractValue(rawOut, "USB powered:");
            string tech = ExtractValue(rawOut, "technology:");
            string cycles = !string.IsNullOrWhiteSpace(data.cyc) && data.cyc.All(char.IsDigit) ? data.cyc : "—";

            string levelText = level.Length > 0 ? level + "%" : "—";
            string voltText = "—";
            if (long.TryParse(voltage, NumberStyles.Integer, PageInv, out long mv))
                voltText = (mv / 1000.0).ToString("0.00", PageInv) + "V";
            string tempText = "—";
            if (int.TryParse(temp, NumberStyles.Integer, PageInv, out int t10))
                tempText = (t10 / 10.0).ToString("0.0", PageInv) + "°C";

            TxtPageBatterySummary.Text =
                $"Nível: {levelText}  •  Status: {MapBatteryStatus(status)}  •  Saúde: {MapBatteryHealth(health)}  •  Tensão: {voltText}  •  Ciclos: {cycles}";
            TxtPageBatteryStatus.Text =
                $"Presente: {ValorOuTraco(present)}  •  Temperatura: {tempText}  •  AC: {ValorOuTraco(ac)}  •  USB: {ValorOuTraco(usb)}  •  Tecnologia: {ValorOuTraco(tech)}";
            TxtPageBatteryRaw.Text = rawOut.Length > 0 ? rawOut : "(sem saída do dumpsys battery)";
        }

        private async void BtnPageBatteryRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private async void BtnPageBatteryTest_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(2, BtnPageBatteryTest,
                text => TxtPageBatteryRaw.Text = text,
                status => TxtPageBatteryStatus.Text = status);
        }

        private void BtnPageBatteryExport_Click(object sender, RoutedEventArgs e)
        {
            string content = TxtPageBatterySummary.Text + Environment.NewLine + TxtPageBatteryStatus.Text + Environment.NewLine +
                             new string('-', 64) + Environment.NewLine + TxtPageBatteryRaw.Text;
            string path = SalvarTextoNoAparelho("bateria", content);
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível salvar o diagnóstico de bateria.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Diagnóstico de bateria salvo em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Monitor de CPU & Memória
        // ------------------------------------------------------------------
        private async Task CarregarPaginaPerformanceAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                TxtPagePerfCpu.Text = "—";
                TxtPagePerfRam.Text = "—";
                TxtPagePerfTemp.Text = "—";
                TxtPagePerfGpu.Text = "—";
                TxtPagePerfOut.Text = SemDispositivo;
                return;
            }

            string serial = sel.Serial;
            while (_perfBusy) await Task.Delay(100);
            _perfBusy = true;
            PerformanceSample sample;
            string extra;
            try
            {
                (sample, extra) = await Task.Run(() =>
                {
                    var s = ColetarPerformance(serial);
                    string cmd = "dumpsys cpuinfo | head -n 25; echo; cat /proc/meminfo | head -n 12; echo; uptime; echo; cat /proc/loadavg";
                    string e = RunShell(serial, cmd, 8192);
                    return (s, e);
                });
            }
            finally
            {
                _perfBusy = false;
            }
            if (_selected == null || _selected.Serial != serial) return;

            TxtPagePerfCpu.Text = sample.Cpu >= 0 ? $"{sample.Cpu:0}%" : "—";
            string ramText = "—";
            if (sample.MemTotalKb > 0)
            {
                double totalGb = sample.MemTotalKb / 1024.0 / 1024.0;
                double usedGb = Math.Max(0, sample.MemTotalKb - sample.MemAvailKb) / 1024.0 / 1024.0;
                ramText = $"{usedGb:0.0}/{totalGb:0.0} GB";
            }
            TxtPagePerfRam.Text = ramText;
            TxtPagePerfTemp.Text = sample.TempC > 0 ? $"{sample.TempC:0.0}°C" : "—";
            TxtPagePerfGpu.Text = sample.Gpu >= 0 ? $"{sample.Gpu:0}%" : "—";

            var sb = new StringBuilder();
            sb.AppendLine($"Núcleos detectados: {sample.Cores.Count} | Leitura: {DateTime.Now:HH:mm:ss}");
            if (sample.Cores.Count > 0)
                sb.AppendLine("Uso por núcleo: " + string.Join(" | ", sample.Cores.Select((c, i) => $"CPU{i}: {c:0}%")));
            sb.AppendLine(new string('-', 64));
            sb.AppendLine(string.IsNullOrWhiteSpace(extra) ? "(sem saída)" : extra);
            TxtPagePerfOut.Text = sb.ToString();
        }

        private async void BtnPagePerfRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private void BtnPagePerfExport_Click(object sender, RoutedEventArgs e)
        {
            string content = $"CPU: {TxtPagePerfCpu.Text}\nRAM: {TxtPagePerfRam.Text}\nTemperatura: {TxtPagePerfTemp.Text}\nGPU: {TxtPagePerfGpu.Text}\n\n{TxtPagePerfOut.Text}";
            string path = SalvarTextoNoAparelho("desempenho", content);
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível salvar o relatório de desempenho.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Relatório de desempenho salvo em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Armazenamento & Arquivos
        // ------------------------------------------------------------------
        private async Task CarregarPaginaStorageAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                TxtPageStorageOut.Text = SemDispositivo;
                return;
            }
            string serial = sel.Serial;
            TxtPageStorageOut.Text = "Lendo partições e espaço em disco...";
            string output = await Task.Run(() => RunShell(serial, "df -h 2>/dev/null || df -k", 8192));
            if (_selected == null || _selected.Serial != serial) return;
            TxtPageStorageOut.Text = string.IsNullOrWhiteSpace(output) ? "(sem saída de df)" : output;
        }

        private async Task ListarArquivosStorageAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                TxtPageStorageOut.Text = SemDispositivo;
                return;
            }
            string path = (TxtPageStoragePath.Text ?? string.Empty).Trim();
            if (path.Length == 0) path = "/sdcard";
            if (path.IndexOf('\n') >= 0 || path.IndexOf('\r') >= 0)
            {
                TxtPageStorageOut.Text = "Caminho inválido.";
                return;
            }
            string escaped = path.Replace("'", "'\\''");
            string serial = sel.Serial;
            TxtPageStorageOut.Text = "Listando " + path + "...";
            string output = await Task.Run(() => RunShell(serial, $"ls -la '{escaped}' 2>&1 | head -n 200", 16384));
            if (_selected == null || _selected.Serial != serial) return;
            TxtPageStorageOut.Text = $"$ ls -la {path}\n\n{(string.IsNullOrWhiteSpace(output) ? "(sem saída)" : output)}";
        }

        private async void BtnPageStorageRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private async void BtnPageStorageList_Click(object sender, RoutedEventArgs e) => await ListarArquivosStorageAsync();

        private async void TxtPageStoragePath_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await ListarArquivosStorageAsync();
            }
        }

        private async void BtnPageStorageSpeed_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(4, BtnPageStorageSpeed,
                text => TxtPageStorageOut.Text = text);
        }

        private void BtnPageStorageExport_Click(object sender, RoutedEventArgs e)
        {
            string path = SalvarTextoNoAparelho("armazenamento", TxtPageStorageOut.Text ?? string.Empty);
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível salvar a saída de armazenamento.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Saída salva em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Testes de Tela & Sensores
        // ------------------------------------------------------------------
        private async Task CarregarPaginaScreenAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                TxtPageScreenSummary.Text = SemDispositivo;
                TxtPageScreenOut.Text = string.Empty;
                return;
            }
            string serial = sel.Serial;
            string raw = await ExecutarShellAsync(
                "echo @@SIZE; wm size; echo @@DENS; wm density; echo @@LOC; settings get secure location_mode; " +
                "echo @@BT; settings get global bluetooth_on; echo @@WIFI; settings get global wifi_on; " +
                "echo @@SENS; dumpsys sensorservice | head -n 60", 12288);
            if (_selected == null || _selected.Serial != serial) return;

            string size = ExtractLine(Section(raw, "@@SIZE"), "Physical size:");
            if (size.Length == 0) size = PrimeiraLinha(Section(raw, "@@SIZE"));
            string dens = ExtractLine(Section(raw, "@@DENS"), "Physical density:");
            if (dens.Length == 0) dens = PrimeiraLinha(Section(raw, "@@DENS"));
            string loc = PrimeiraLinha(Section(raw, "@@LOC"));
            string bt = PrimeiraLinha(Section(raw, "@@BT"));
            string wifi = PrimeiraLinha(Section(raw, "@@WIFI"));
            string sens = Section(raw, "@@SENS");
            int sensorCount = 0;
            foreach (var l in sens.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (l.TrimStart().StartsWith("0x", StringComparison.OrdinalIgnoreCase)) sensorCount++;

            TxtPageScreenSummary.Text =
                $"Resolução: {ValorOuTraco(size)}  •  Densidade: {(dens.Length > 0 ? dens + " dpi" : "—")}  •  Sensores: {(sensorCount > 0 ? sensorCount.ToString(PageInv) : "—")}  •  " +
                $"Localização: {ValorOuTraco(loc)}  •  Bluetooth: {(bt == "1" ? "Ligado" : bt == "0" ? "Desligado" : "—")}  •  Wi-Fi: {(wifi == "1" ? "Ligado" : wifi == "0" ? "Desligado" : "—")}";
            TxtPageScreenOut.Text = string.IsNullOrWhiteSpace(raw) ? "(sem saída)" : Truncate(raw.Trim(), 8000);
        }

        private async void BtnPageScreenRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private async void BtnPageScreenTouch_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(1, BtnPageScreenTouch, text => TxtPageScreenOut.Text = text);
        }

        private async void BtnPageScreenSensors_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(5, BtnPageScreenSensors, text => TxtPageScreenOut.Text = text);
        }

        private async void BtnPageScreenGps_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(8, BtnPageScreenGps, text => TxtPageScreenOut.Text = text);
        }

        private async void BtnPageScreenVibra_Click(object sender, RoutedEventArgs e)
        {
            await ExecutarTesteNaPaginaAsync(10, BtnPageScreenVibra, text => TxtPageScreenOut.Text = text);
        }

        // ------------------------------------------------------------------
        // Página: Gerenciador de Apps
        // ------------------------------------------------------------------
        private string AppsFilterArg()
        {
            string? f = (CmbPageAppsFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Terceiros";
            return f switch
            {
                "Sistema" => "-s",
                "Todos" => string.Empty,
                _ => "-3"
            };
        }

        private async Task CarregarPaginaAppsAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                _allApps.Clear();
                _pageApps.Clear();
                TxtPageAppsCount.Text = SemDispositivo;
                TxtPageAppsOut.Text = string.Empty;
                return;
            }
            string serial = sel.Serial;
            string arg = AppsFilterArg();
            string cmd = arg.Length > 0 ? "pm list packages " + arg : "pm list packages";
            TxtPageAppsCount.Text = "Carregando lista de aplicativos...";
            string raw = await Task.Run(() => RunShell(serial, cmd, 65536));
            if (_selected == null || _selected.Serial != serial) return;

            _allApps.Clear();
            foreach (var rawLine in (raw ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("package:", StringComparison.OrdinalIgnoreCase)) continue;
                string pkg = line.Substring("package:".Length).Trim();
                if (pkg.Length > 0) _allApps.Add(pkg);
            }
            _allApps.Sort(StringComparer.OrdinalIgnoreCase);
            FiltrarAppsLista();
        }

        private void FiltrarAppsLista()
        {
            string search = (TxtPageAppsSearch.Text ?? string.Empty).Trim();
            var filtered = string.IsNullOrEmpty(search)
                ? _allApps
                : _allApps.Where(p => p.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            _pageApps.Clear();
            foreach (var p in filtered) _pageApps.Add(p);
            string filtro = (CmbPageAppsFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "—";
            if (_selected == null)
                TxtPageAppsCount.Text = SemDispositivo;
            else
                TxtPageAppsCount.Text = $"{_pageApps.Count} app(s) exibido(s) de {_allApps.Count} no filtro \"{filtro}\"" +
                                       (search.Length > 0 ? $" — busca: \"{search}\"" : string.Empty);
            TxtPageAppsOut.Text = _pageApps.Count == 0 && _allApps.Count > 0
                ? "Nenhum pacote corresponde à busca informada."
                : string.Empty;
        }

        private async void BtnPageAppsList_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private async void TxtPageAppsSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                FiltrarAppsLista();
            }
        }

        private async void BtnPageAppsDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null)
            {
                TxtPageAppsOut.Text = SemDispositivo;
                return;
            }
            string? pkg = ListPageApps.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(pkg))
                pkg = (TxtPageAppsSearch.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(pkg))
            {
                TxtPageAppsOut.Text = "Selecione um aplicativo na lista ou digite o nome do pacote na busca.";
                return;
            }
            if (!Regex.IsMatch(pkg, @"^[A-Za-z0-9_\.]+$"))
            {
                TxtPageAppsOut.Text = "Nome de pacote inválido. Use apenas letras, números, ponto e sublinhado (ex.: com.android.settings).";
                return;
            }
            TxtPageAppsOut.Text = "Consultando detalhes de " + pkg + "...";
            string output = await ExecutarShellAsync("dumpsys package " + pkg + " | head -n 140", 16384);
            TxtPageAppsOut.Text = string.IsNullOrWhiteSpace(output) ? "(sem detalhes para " + pkg + ")" : output;
        }

        private void BtnPageAppsExport_Click(object sender, RoutedEventArgs e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("TACE - Lista de Pacotes");
            sb.AppendLine("Gerado em: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", PageInv));
            if (_selected != null)
            {
                sb.AppendLine("Aparelho : " + _selected.Modelo);
                sb.AppendLine("Serial   : " + _selected.Serial);
            }
            sb.AppendLine("Filtro   : " + ((CmbPageAppsFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "—"));
            sb.AppendLine(new string('-', 64));
            foreach (var p in _pageApps) sb.AppendLine(p);
            string path = SalvarTextoNoAparelho("apps", sb.ToString());
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível exportar a lista de aplicativos.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Lista de aplicativos salva em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Terminal & Shell ADB
        // ------------------------------------------------------------------
        private void GarantirBoasVindasTerminal()
        {
            if (_pageTerminalBuffer.Length > 0) return;
            AppendTerminalPage("Terminal Shell ADB — digite um comando ou use os atalhos acima.", MutedBrush);
            if (_selected != null)
                AppendTerminalPage($"Aparelho: {_selected.Modelo} ({_selected.Serial})", ConsoleCyanBrush);
            else
                AppendTerminalPage(SemDispositivo, AmberBrush);
        }

        private void AppendTerminalPage(string text, Brush? color = null)
        {
            if (text == null) return;
            _pageTerminalBuffer.AppendLine(text);
            var para = new Paragraph(new Run(text))
            {
                Margin = new Thickness(0),
                Foreground = color ?? ConsoleTextBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5
            };
            RtbPageTerminal.Document.Blocks.Add(para);
            while (RtbPageTerminal.Document.Blocks.Count > 1200)
            {
                var first = RtbPageTerminal.Document.Blocks.FirstBlock;
                if (first == null) break;
                RtbPageTerminal.Document.Blocks.Remove(first);
            }
            RtbPageTerminal.ScrollToEnd();
        }

        private async Task ExecutarComandoPaginaTerminalAsync(string raw)
        {
            string display = (raw ?? string.Empty).Trim();
            if (display.Length == 0) return;
            if (_selected == null)
            {
                AppendTerminalPage(SemDispositivo, AmberBrush);
                return;
            }
            if (_termHistory.Count == 0 || !string.Equals(_termHistory[_termHistory.Count - 1], display, StringComparison.Ordinal))
            {
                _termHistory.Add(display);
                if (_termHistory.Count > 60) _termHistory.RemoveAt(0);
            }
            _termHistoryIndex = _termHistory.Count;
            string deviceCmd = NormalizeDeviceCommand(display);
            if (deviceCmd.Length == 0)
            {
                AppendTerminalPage("Comando vazio após normalização.", AmberBrush);
                return;
            }
            AppendTerminalPage("$ " + display, ConsoleCyanBrush);
            string output = await ExecutarShellAsync(deviceCmd, 32768);
            AppendTerminalPage(string.IsNullOrWhiteSpace(output) ? "(sem saída)" : output, ConsoleTextBrush);
        }

        private async void BtnPageTermPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string cmd) return;
            TxtPageTermCmd.Text = cmd;
            await ExecutarComandoPaginaTerminalAsync(cmd);
        }

        private async void BtnPageTermRun_Click(object sender, RoutedEventArgs e)
            => await ExecutarComandoPaginaTerminalAsync(TxtPageTermCmd.Text);

        private async void TxtPageTermCmd_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await ExecutarComandoPaginaTerminalAsync(TxtPageTermCmd.Text);
            }
            else if (e.Key == Key.Up && _termHistory.Count > 0)
            {
                e.Handled = true;
                if (_termHistoryIndex >= _termHistory.Count) _termHistoryIndex = _termHistory.Count - 1;
                else if (_termHistoryIndex > 0) _termHistoryIndex--;
                TxtPageTermCmd.Text = _termHistory[_termHistoryIndex];
                TxtPageTermCmd.CaretIndex = TxtPageTermCmd.Text.Length;
            }
            else if (e.Key == Key.Down && _termHistory.Count > 0)
            {
                e.Handled = true;
                if (_termHistoryIndex < _termHistory.Count - 1)
                {
                    _termHistoryIndex++;
                    TxtPageTermCmd.Text = _termHistory[_termHistoryIndex];
                }
                else
                {
                    _termHistoryIndex = _termHistory.Count;
                    TxtPageTermCmd.Text = string.Empty;
                }
                TxtPageTermCmd.CaretIndex = TxtPageTermCmd.Text.Length;
            }
        }

        private void BtnPageTermClear_Click(object sender, RoutedEventArgs e)
        {
            _pageTerminalBuffer.Clear();
            RtbPageTerminal.Document.Blocks.Clear();
        }

        private void BtnPageTermExport_Click(object sender, RoutedEventArgs e)
        {
            string path = SalvarTextoNoAparelho("terminal", _pageTerminalBuffer.ToString());
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível exportar a saída do terminal.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Saída do terminal salva em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Analisador de Logcat
        // ------------------------------------------------------------------
        private async Task CarregarPaginaLogcatAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                _logcatRawLines.Clear();
                _logcatFilteredLines.Clear();
                RtbPageLogcat.Document.Blocks.Clear();
                TxtPageLogcatSummary.Text = SemDispositivo;
                return;
            }
            string serial = sel.Serial;
            TxtPageLogcatSummary.Text = "Lendo logcat do aparelho...";
            string raw = await Task.Run(() => RunShell(serial, "logcat -d -t 600", 65536));
            if (_selected == null || _selected.Serial != serial) return;

            _logcatRawLines.Clear();
            foreach (var rawLine in (raw ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                _logcatRawLines.Add(rawLine);
            AplicarFiltroLogcat();
        }

        private static char DetectLogcatLevel(string line)
        {
            var m = Regex.Match(line, @"\s([VDIWEF])/", RegexOptions.IgnoreCase);
            return m.Success ? char.ToUpperInvariant(m.Groups[1].Value[0]) : '?';
        }

        private static bool LogcatLevelMatches(char level, string filter) => filter switch
        {
            "ERRO" => level == 'E' || level == 'F',
            "AVISO" => level == 'W',
            "INFO" => level == 'I',
            "DEBUG" => level == 'D',
            "VERBOSO" => level == 'V',
            _ => true
        };

        private void AplicarFiltroLogcat()
        {
            string levelFilter = (CmbPageLogcatLevel.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Todos";
            string search = (TxtPageLogcatSearch.Text ?? string.Empty).Trim();

            _logcatFilteredLines.Clear();
            int cE = 0, cF = 0, cW = 0, cI = 0, cD = 0, cV = 0;
            foreach (var line in _logcatRawLines)
            {
                char lvl = DetectLogcatLevel(line);
                switch (lvl)
                {
                    case 'E': cE++; break;
                    case 'F': cF++; break;
                    case 'W': cW++; break;
                    case 'I': cI++; break;
                    case 'D': cD++; break;
                    case 'V': cV++; break;
                }
                if (!LogcatLevelMatches(lvl, levelFilter)) continue;
                if (search.Length > 0 && line.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _logcatFilteredLines.Add(line);
            }

            RenderLogcatLines();
            TxtPageLogcatSummary.Text =
                $"Exibindo {_logcatFilteredLines.Count} de {_logcatRawLines.Count} linha(s)  •  E: {cE}  •  F: {cF}  •  W: {cW}  •  I: {cI}  •  D: {cD}  •  V: {cV}" +
                $"  •  Filtro: {levelFilter}" + (search.Length > 0 ? $"  •  Busca: \"{search}\"" : string.Empty);
        }

        private void RenderLogcatLines()
        {
            RtbPageLogcat.Document.Blocks.Clear();
            if (_logcatFilteredLines.Count == 0)
            {
                RtbPageLogcat.Document.Blocks.Add(new Paragraph(new Run(_logcatRawLines.Count == 0
                    ? "Nenhuma linha de logcat carregada. Clique em Atualizar."
                    : "Nenhuma linha corresponde ao filtro selecionado."))
                {
                    Margin = new Thickness(0),
                    Foreground = MutedBrush,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10.5
                });
                return;
            }
            int start = Math.Max(0, _logcatFilteredLines.Count - 800);
            for (int i = start; i < _logcatFilteredLines.Count; i++)
            {
                string line = _logcatFilteredLines[i];
                char lvl = DetectLogcatLevel(line);
                Brush color = lvl switch
                {
                    'E' or 'F' => RedBrush,
                    'W' => AmberBrush,
                    'I' => BrushFromHex("#7DD3FC"),
                    'D' => ConsoleCyanBrush,
                    'V' => MutedBrush,
                    _ => ConsoleTextBrush
                };
                RtbPageLogcat.Document.Blocks.Add(new Paragraph(new Run(line))
                {
                    Margin = new Thickness(0),
                    Foreground = color,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10.5
                });
            }
            RtbPageLogcat.ScrollToEnd();
        }

        private async void BtnPageLogcatRefresh_Click(object sender, RoutedEventArgs e) => await RecarregarPaginaAtivaAsync();

        private void BtnPageLogcatApply_Click(object sender, RoutedEventArgs e) => AplicarFiltroLogcat();

        private void TxtPageLogcatSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AplicarFiltroLogcat();
            }
        }

        private void BtnPageLogcatExport_Click(object sender, RoutedEventArgs e)
        {
            string levelFilter = (CmbPageLogcatLevel.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Todos";
            string search = (TxtPageLogcatSearch.Text ?? string.Empty).Trim();
            var sb = new StringBuilder();
            sb.AppendLine("TACE - Logcat (linhas filtradas)");
            sb.AppendLine("Gerado em: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", PageInv));
            if (_selected != null)
            {
                sb.AppendLine("Aparelho : " + _selected.Modelo);
                sb.AppendLine("Serial   : " + _selected.Serial);
            }
            sb.AppendLine($"Filtro   : {levelFilter}" + (search.Length > 0 ? $" | Busca: {search}" : string.Empty));
            sb.AppendLine(new string('-', 64));
            foreach (var l in _logcatFilteredLines) sb.AppendLine(l);
            string path = SalvarTextoNoAparelho("logcat", sb.ToString());
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível exportar o logcat.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Logcat filtrado salvo em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Página: Relatórios de Diagnóstico
        // ------------------------------------------------------------------
        private void CarregarPaginaReports()
        {
            var sb = new StringBuilder();
            string baseDir = DiagnosticoStorage.BaseDirectory;
            var sel = _selected;
            if (sel == null)
            {
                TxtPageReportsPath.Text = baseDir;
                TxtPageReportsSummary.Text = "Nenhum dispositivo conectado. Exibindo pastas de aparelhos já registradas.";
                sb.AppendLine("Selecione um equipamento para consultar o histórico e as sessões.");
                sb.AppendLine();
                if (Directory.Exists(baseDir))
                {
                    try
                    {
                        var dirs = Directory.GetDirectories(baseDir)
                            .OrderByDescending(d => Directory.GetLastWriteTime(d))
                            .Take(30).ToList();
                        sb.AppendLine($"Pastas de aparelhos encontradas ({dirs.Count}):");
                        foreach (var d in dirs) sb.AppendLine(" • " + Path.GetFileName(d));
                        if (dirs.Count == 0) sb.AppendLine("(nenhuma pasta de aparelho ainda)");
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine("Falha ao listar pastas: " + ex.Message);
                    }
                }
                else
                {
                    sb.AppendLine("A pasta de registros ainda não existe.");
                }
                TxtPageReportsOut.Text = sb.ToString();
                return;
            }

            try
            {
                var folder = ObterOuCriarPastaAparelho(sel);
                TxtPageReportsPath.Text = folder.Pasta;

                var historico = DiagnosticoStorage.LerHistoricoRecente(folder, 60);
                string sessDir = Path.Combine(folder.Pasta, "sessoes");
                var sessoes = Directory.Exists(sessDir)
                    ? Directory.GetFiles(sessDir, "*.txt").OrderByDescending(File.GetLastWriteTimeUtc).Take(30).ToList()
                    : new List<string>();
                var consolesDir = Path.Combine(folder.Pasta, "console");
                int consoles = Directory.Exists(consolesDir) ? Directory.GetFiles(consolesDir, "*.txt").Length : 0;
                string estadoPath = Path.Combine(folder.Pasta, "estado_atual.txt");

                TxtPageReportsSummary.Text =
                    $"Histórico: {historico.Count} linha(s) (CSV)  •  Sessões: {sessoes.Count}  •  Consoles: {consoles}  •  Estado atual: {(File.Exists(estadoPath) ? "salvo" : "ainda não gerado")}";

                sb.AppendLine("=== HISTÓRICO RECENTE (CSV) ===");
                if (historico.Count == 0)
                    sb.AppendLine("Nenhum teste registrado ainda para este aparelho.");
                else
                    foreach (var l in historico) sb.AppendLine(l);

                sb.AppendLine();
                sb.AppendLine("=== SESSÕES SALVAS (mais recentes) ===");
                if (sessoes.Count == 0)
                    sb.AppendLine("Nenhuma sessão de relatório salva ainda.");
                else
                    foreach (var f in sessoes)
                    {
                        try
                        {
                            var fi = new FileInfo(f);
                            sb.AppendLine($"{fi.LastWriteTime:yyyy-MM-dd HH:mm:ss}  •  {fi.Name}  ({fi.Length / 1024.0:0.0} KB)");
                        }
                        catch { sb.AppendLine(Path.GetFileName(f)); }
                    }
                TxtPageReportsOut.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                TxtPageReportsSummary.Text = "Falha ao carregar relatórios: " + ex.Message;
                TxtPageReportsOut.Text = string.Empty;
            }
        }

        private void BtnPageReportsRefresh_Click(object sender, RoutedEventArgs e) => CarregarPaginaReports();

        private void BtnPageReportsOpen_Click(object sender, RoutedEventArgs e)
        {
            var folder = _selected != null ? ObterOuCriarPastaAparelho(_selected) : _deviceFolder;
            DiagnosticoStorage.AbrirPasta(folder);
        }

        private void BtnPageReportsSave_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null)
            {
                TxtPageReportsSummary.Text = SemDispositivo;
                return;
            }
            try
            {
                var folder = ObterOuCriarPastaAparelho(_selected);
                DiagnosticoStorage.SalvarEstadoAtual(folder, ColetarEstadoAtual());
                CarregarPaginaReports();
                TxtPageReportsSummary.Text = "Estado atual salvo em estado_atual.txt  •  " + TxtPageReportsSummary.Text;
            }
            catch (Exception ex)
            {
                TxtPageReportsSummary.Text = "Falha ao salvar estado atual: " + ex.Message;
            }
        }

        private void BtnPageReportsExport_Click(object sender, RoutedEventArgs e)
        {
            var folder = _selected != null ? ObterOuCriarPastaAparelho(_selected) : _deviceFolder;
            string file = DiagnosticoStorage.SalvarConsole(folder, _consoleBuffer.ToString());
            if (string.IsNullOrWhiteSpace(file))
            {
                MessageBox.Show("Não foi possível exportar o console.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Console exportado em:\n" + file, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
            CarregarPaginaReports();
        }

        // ------------------------------------------------------------------
        // Página: Ferramentas & Utilitários
        // ------------------------------------------------------------------
        private async void BtnPageTool_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string cmd) return;
            if (_selected == null)
            {
                TxtPageToolsOut.Text = SemDispositivo;
                return;
            }
            string title = btn.Content?.ToString() ?? "Ferramenta";
            var sel = _selected;
            btn.IsEnabled = false;
            TxtPageToolsOut.Text = $"Executando {title}...";
            try
            {
                string output = await Task.Run(() => RunShell(sel.Serial, cmd, 16384));
                if (_selected == null || _selected.Serial != sel.Serial) return;
                TxtPageToolsOut.Text = $"=== {title} ===\n$ {cmd}\n\n{(string.IsNullOrWhiteSpace(output) ? "(sem saída)" : output)}";
            }
            catch (Exception ex)
            {
                TxtPageToolsOut.Text = "Falha ao executar ferramenta: " + ex.Message;
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }

        private void BtnPageToolsCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(TxtPageToolsOut.Text ?? string.Empty);
                MessageBox.Show("Saída copiada para a área de transferência.", "Copiar", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Falha ao copiar: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnPageToolsExport_Click(object sender, RoutedEventArgs e)
        {
            string path = SalvarTextoNoAparelho("ferramentas", TxtPageToolsOut.Text ?? string.Empty);
            if (path.Length == 0)
            {
                MessageBox.Show("Não foi possível exportar a saída da ferramenta.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show("Saída salva em:\n" + path, "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

    }
}
