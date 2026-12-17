using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace TACEUI.Views
{
    /// <summary>
    /// Diagnóstico de equipamento via ADB — painel completo com informações,
    /// monitores de desempenho em tempo real, matriz de testes, console ADB/logcat
    /// e resumo de bateria com atalhos de função.
    /// Autor: Jordan Araujo | TACE
    /// </summary>
    public partial class DiagnosticoView : UserControl
    {
        // Espelho de AdbDevice do motor (layout idêntico ao MonitorView).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        public struct AdbDevice
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string serial;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string model;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string manufacturer;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string android_version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string api_level;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string battery;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string imei;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string mac;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string usb_port;
            public int authorized;
        }

        [DllImport("BotEngine.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Engine_RefreshDevices();

        [DllImport("BotEngine.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Engine_GetDeviceCount();

        [DllImport("BotEngine.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Engine_GetDevice(int index, ref AdbDevice out_device);

        [DllImport("BotEngine.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void Engine_RunAdbShell(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string serial,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string command,
            StringBuilder out_log,
            int max_len);

        public class DeviceOption
        {
            public string Serial { get; set; } = string.Empty;
            public string Modelo { get; set; } = string.Empty;
            public string Fabricante { get; set; } = string.Empty;
            public string Versao { get; set; } = string.Empty;
            public string MAC { get; set; } = string.Empty;
            public string USBPort { get; set; } = string.Empty;
            public int Autorizado { get; set; }
            public string Display => $"{Modelo} — {Serial} ({Versao})";
        }

        public class InfoItem
        {
            public string Label { get; set; } = string.Empty;
            public string Value { get; set; } = string.Empty;
        }

        public class TestResult : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            private string _nome = "", _detalhe = "", _status = "", _saida = "";
            private Brush _statusBrush = Brushes.Gray;

            public string Nome { get => _nome; set { _nome = value; Raise(nameof(Nome)); } }
            public string Detalhe { get => _detalhe; set { _detalhe = value; Raise(nameof(Detalhe)); } }
            public string Status { get => _status; set { _status = value; Raise(nameof(Status)); } }
            public string Saida { get => _saida; set { _saida = value; Raise(nameof(Saida)); } }
            public Brush StatusBrush { get => _statusBrush; set { _statusBrush = value; Raise(nameof(StatusBrush)); } }

            private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        }

        private readonly ObservableCollection<DeviceOption> _devices = new();
        private readonly ObservableCollection<TestResult> _results = new();
        private readonly ObservableCollection<InfoItem> _info = new();
        private readonly List<double> _tempHistory = new();
        private DeviceOption _selected = null!;
        private bool _isRunning;
        private CancellationTokenSource _cts = null!;
        private string _consoleTab = "logcat";
        private DispatcherTimer _perfTimer = null!;

        private static readonly string[] TestNames =
        {
            "Shell ADB (baseline)",
            "Boot completo",
            "Versão do Android",
            "Modelo / produto",
            "Resolução e densidade da tela",
            "Bateria",
            "Armazenamento /data",
            "Memória RAM",
            "CPU / ABI",
            "Root (su)",
            "Estado da tela (wakefulness)",
            "Modo avião",
            "Data / hora"
        };

        private const int TestCount = 13;

        public DiagnosticoView()
        {
            InitializeComponent();
            ListResults.ItemsSource = _results;
            ListInfo.ItemsSource = _info;

            Loaded += (s, e) =>
            {
                AtualizarDispositivos();
                _perfTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _perfTimer.Tick += (s2, e2) => AtualizarPerformance();
                _perfTimer.Start();
            };
            Unloaded += (s, e) => { if (_perfTimer != null) _perfTimer.Stop(); };
        }

        // ------------------------------------------------------------------
        // Dispositivos / informações
        // ------------------------------------------------------------------
        private void AtualizarDispositivos()
        {
            try
            {
                Engine_RefreshDevices();
                int count = Engine_GetDeviceCount();
                var list = new ObservableCollection<DeviceOption>();

                for (int i = 0; i < count; i++)
                {
                    var dev = new AdbDevice();
                    Engine_GetDevice(i, ref dev);
                    if (dev.authorized != 1) continue;
                    if (string.IsNullOrWhiteSpace(dev.serial)) continue;

                    string ver = !string.IsNullOrEmpty(dev.android_version)
                        ? $"Android {dev.android_version}"
                        : (!string.IsNullOrEmpty(dev.api_level) ? $"API {dev.api_level}" : "—");

                    list.Add(new DeviceOption
                    {
                        Serial = dev.serial,
                        Modelo = string.IsNullOrEmpty(dev.model) ? "Dispositivo" : dev.model,
                        Fabricante = dev.manufacturer ?? string.Empty,
                        Versao = ver,
                        MAC = dev.mac,
                        USBPort = dev.usb_port,
                        Autorizado = dev.authorized
                    });
                }

                _devices.Clear();
                foreach (var d in list) _devices.Add(d);
                CmbDispositivo.ItemsSource = _devices;

                if (_devices.Count > 0)
                {
                    CmbDispositivo.SelectedIndex = 0;
                    _selected = _devices[0];
                    BtnExecutar.IsEnabled = true;
                    AtualizarInfo();
                    UpdateBatterySummary();
                }
                else
                {
                    CmbDispositivo.SelectedItem = null!;
                    _selected = null!;
                    BtnExecutar.IsEnabled = false;
                    ListInfo.Items.Clear();
                    TxtDeviceStatus.Text = "Nenhum dispositivo conectado";
                }

                if (TxtDiagnosticoBadge != null)
                {
                    TxtDiagnosticoBadge.Text = _devices.Count == 0 ? "SEM DISPOSITIVO" : $"{_devices.Count} DISPOSITIVO(S)";
                    TxtDiagnosticoBadge.Foreground = _devices.Count == 0 ? BrushFromHex("#A78BFA") : BrushFromHex("#34D399");
                }

                if (_selected != null)
                    TxtDeviceStatus.Text = $"{_selected.Modelo} • {_selected.Serial} • USB • ADB AUTORIZADO";
            }
            catch (Exception ex)
            {
                TxtConsole.Text = "Falha ao consultar dispositivos:\n" + ex.Message;
                if (TxtDiagnosticoBadge != null)
                {
                    TxtDiagnosticoBadge.Text = "ERRO";
                    TxtDiagnosticoBadge.Foreground = BrushFromHex("#F87171");
                }
            }
        }

        private void BtnAtualizarDispositivo_Click(object sender, RoutedEventArgs e) => AtualizarDispositivos();

        private void CmbDispositivo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _selected = CmbDispositivo.SelectedItem as DeviceOption ?? null!;
            if (_selected != null)
            {
                TxtDeviceStatus.Text = $"{_selected.Modelo} • {_selected.Serial} • USB • ADB AUTORIZADO";
                AtualizarInfo();
                UpdateBatterySummary();
                BtnExecutar.IsEnabled = !_isRunning;
            }
            else
            {
                BtnExecutar.IsEnabled = false;
            }
        }

        private void AtualizarInfo()
        {
            _info.Clear();
            if (_selected == null) return;

            string serial = _selected.Serial;
            try
            {
                string model = _selected.Modelo;
                string mfr = _selected.Fabricante;
                string serialId = _selected.Serial;
                string mac = string.IsNullOrEmpty(_selected.MAC) || _selected.MAC == "N/A" || _selected.MAC == "---" ? "N/A" : _selected.MAC;

                string release = GetProp(serial, "ro.build.version.release");
                string sdk = GetProp(serial, "ro.build.version.sdk");
                string androidVer = !string.IsNullOrEmpty(release) ? $"{release} (API {sdk})" : _selected.Versao;

                // CPU: ABI + núcleos
                string cpuInfo = RunShell(serial, "cat /proc/cpuinfo");
                int cores = CountLinesContaining(cpuInfo, "processor");
                string abi = GetProp(serial, "ro.product.cpu.abi");
                string cpuText = $"ABI: {abi}";
                if (cores > 0) cpuText += $" | {cores} núcleos";

                // RAM total
                long memTotal = ParseMeminfo(RunShell(serial, "cat /proc/meminfo"), "MemTotal:");
                string ramText = memTotal > 0 ? $"{memTotal / 1024.0 / 1024.0:0.0} GB" : "—";

                // Armazenamento
                string df = RunShell(serial, "df /data");
                string storageText = FormatStorage(df);

                // SELinux
                string selinux = GetProp(serial, "ro.selinux");
                string selinuxText = selinux switch
                {
                    "1" => "Enforcing",
                    "0" => "Permissive",
                    _ => string.IsNullOrEmpty(selinux) ? "—" : selinux
                };

                // Root
                string su = RunShell(serial, "su -c id");
                bool rooted = su.Contains("uid=0");
                string rootText = rooted ? "Raizado" : "Não raizado";

                string conn = "ADB AUTORIZADO";
                if (!string.IsNullOrEmpty(_selected.USBPort)) conn = $"USB {_selected.USBPort} • ADB AUTORIZADO";

                _info.Add(new InfoItem { Label = "Nome do Dispositivo", Value = model });
                _info.Add(new InfoItem { Label = "Marca", Value = string.IsNullOrEmpty(mfr) ? "—" : mfr });
                _info.Add(new InfoItem { Label = "Modelo", Value = model });
                _info.Add(new InfoItem { Label = "Número de Série", Value = serialId });
                _info.Add(new InfoItem { Label = "Endereço MAC (Wi-Fi)", Value = mac });
                _info.Add(new InfoItem { Label = "Versão do Android", Value = androidVer });
                _info.Add(new InfoItem { Label = "Processador (CPU)", Value = cpuText });
                _info.Add(new InfoItem { Label = "Memória RAM", Value = ramText });
                _info.Add(new InfoItem { Label = "Armazenamento", Value = storageText });
                _info.Add(new InfoItem { Label = "Status Root", Value = rootText });
                _info.Add(new InfoItem { Label = "SELinux", Value = selinuxText });
                _info.Add(new InfoItem { Label = "Conexão ADB", Value = conn });
            }
            catch
            {
                _info.Add(new InfoItem { Label = "Erro", Value = "Falha ao ler informações do aparelho." });
            }
        }

        private string FormatStorage(string df)
        {
            foreach (var line in df.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 5 && p[4].EndsWith("%"))
                {
                    // p[1] Size, p[2] Used, p[3] Available
                    return $"{p[2]} / {p[1]} ({p[4]})";
                }
            }
            return "—";
        }

        private void UpdateBatterySummary()
        {
            if (_selected == null) { TxtBatterySummary.Text = "—"; return; }
            string bat = RunShell(_selected.Serial, "dumpsys battery");
            int level = ParseInt(ExtractValue(bat, "level:"));
            string health = ExtractValue(bat, "health:");
            string voltage = ExtractValue(bat, "voltage:");
            string temp = ExtractValue(bat, "temperature:");

            string healthText = MapBatteryHealth(health);
            string tempText = "";
            if (!string.IsNullOrEmpty(temp) && temp.All(char.IsDigit))
                tempText = $"{int.Parse(temp) / 10.0:0.0}°C";
            else if (!string.IsNullOrEmpty(temp))
                tempText = temp;

            string voltText = !string.IsNullOrEmpty(voltage) ? $"{int.Parse(voltage) / 1000.0:0.00}V" : "—";

            TxtBatterySummary.Text = $"Nível: {level}%  |  Saúde: {healthText}  |  Voltagem: {voltText}  |  Temp: {tempText}\n(ciclos de carga não expostos via dumpsys battery)";
        }

        private static string MapBatteryHealth(string code)
        {
            return code switch
            {
                "2" => "Good",
                "3" => "Overheat",
                "4" => "Dead",
                "5" => "Over voltage",
                "6" => "Cold",
                "7" => "Charging",
                _ => string.IsNullOrEmpty(code) ? "—" : $"Unknown({code})"
            };
        }

        // ------------------------------------------------------------------
        // Desempenho em tempo real
        // ------------------------------------------------------------------
        private void AtualizarPerformance()
        {
            if (_selected == null || _isRunning) return;

            try
            {
                string serial = _selected.Serial;

                // CPU
                double cpu = ParseCpuPercent(RunShell(serial, "dumpsys cpuinfo"));
                if (cpu >= 0)
                {
                    TxtCpuPct.Text = $"{cpu:0}%";
                    PgbCpu.Value = Math.Max(0, Math.Min(100, cpu));
                }

                // RAM
                string mem = RunShell(serial, "cat /proc/meminfo");
                long total = ParseMeminfo(mem, "MemTotal:");
                long avail = ParseMeminfo(mem, "MemAvailable:");
                if (total > 0)
                {
                    double usedPct = 100.0 - (double)avail / total * 100.0;
                    TxtRamPct.Text = $"{usedPct:0}%";
                    PgbRam.Value = Math.Max(0, Math.Min(100, usedPct));
                    double usedGB = (total - avail) / 1024.0 / 1024.0;
                    double totalGB = total / 1024.0 / 1024.0;
                    TxtRamMin.Text = $"{usedGB:0.0} / {totalGB:0.0} GB ({usedPct:0}%)";
                }

                // Temperatura
                double temp = ReadTemperature(serial);
                if (temp > 0)
                {
                    TxtTemp.Text = $"{temp:0.0}°C";
                    _tempHistory.Add(temp);
                    if (_tempHistory.Count > 60) _tempHistory.RemoveAt(0);

                    string status;
                    if (temp >= 41.5) { status = "CRÍTICO"; TxtTempStatus.Foreground = BrushFromHex("#F87171"); TempStatusBadge.Background = BrushFromHex("#2A1416"); TempStatusBadge.BorderBrush = BrushFromHex("#7A2A30"); }
                    else if (temp >= 38) { status = "ALTO"; TxtTempStatus.Foreground = BrushFromHex("#FBBF24"); TempStatusBadge.Background = BrushFromHex("#2A2414"); TempStatusBadge.BorderBrush = BrushFromHex("#7A672A"); }
                    else { status = "NORMAL"; TxtTempStatus.Foreground = BrushFromHex("#3FB950"); TempStatusBadge.Background = BrushFromHex("#0F2A1A"); TempStatusBadge.BorderBrush = BrushFromHex("#276749"); }
                    TxtTempStatus.Text = status;

                    TxtThrottleStatus.Text = temp >= 41.5
                        ? "CPU Throttling: ATIVO"
                        : $"CPU Throttling: INATIVO ({(100 - Math.Max(0, Math.Min(100, (temp - 32) / (41.5 - 32) * 100))):0}% Estabilidade)";

                    DrawChart();
                }
            }
            catch { }
        }

        private static double ReadTemperature(string serial)
        {
            string raw = RunShell(serial, "cat /sys/class/thermal/thermal_zone0/temp");
            if (raw.Length > 0 && double.TryParse(raw.Trim(), out double milli) && milli > 100)
                return milli / 1000.0;

            string th = RunShell(serial, "dumpsys thermalservice");
            foreach (var line in th.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Contains("Temperature:"))
                {
                    string v = line.Substring(line.IndexOf("Temperature:") + "Temperature:".Length).Trim().Split(' ')[0];
                    if (double.TryParse(v, out double t) && t > -50 && t < 150) return t;
                }
            }
            return -1;
        }

        private void DrawChart()
        {
            if (_tempHistory.Count < 2) { TmpChart.Points = null; return; }

            double w = TmpChart.ActualWidth > 10 ? TmpChart.ActualWidth : 400;
            double h = TmpChart.ActualHeight > 10 ? TmpChart.ActualHeight : 90;
            double min = 20, max = 50;
            var sb = new StringBuilder();
            for (int i = 0; i < _tempHistory.Count; i++)
            {
                double x = (double)i / (_tempHistory.Count - 1) * w;
                double t = Math.Max(min, Math.Min(max, _tempHistory[i]));
                double y = h - (t - min) / (max - min) * h;
                if (i == 0) sb.Append($"0,{y:0} ");
                else sb.Append($"{x:0},{y:0} ");
            }
            TmpChart.Points = new PointCollection();
            foreach (var pt in sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = pt.Split(',');
                if (xy.Length == 2 && double.TryParse(xy[0], out double x) && double.TryParse(xy[1], out double y))
                    TmpChart.Points.Add(new Point(x, y));
            }
        }

        private static double ParseCpuPercent(string text)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int idx = line.IndexOf('%');
                if (idx > 0)
                {
                    string part = line.Substring(0, idx);
                    var tokens = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length > 0 && double.TryParse(tokens[tokens.Length - 1], out double v))
                        return v;
                }
            }
            return -1;
        }

        private static int CountLinesContaining(string text, string needle)
        {
            int n = 0;
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.Contains(needle)) n++;
            return n;
        }

        // ------------------------------------------------------------------
        // Execução dos testes
        // ------------------------------------------------------------------
        private async void BtnExecutar_Click(object sender, RoutedEventArgs e) => await ExecutarTodosAsync();

        private async Task ExecutarTodosAsync()
        {
            if (_selected == null || _isRunning) return;

            _isRunning = true;
            BtnExecutar.IsEnabled = false;
            BtnParar.IsEnabled = true;
            BtnAtualizarDispositivo.IsEnabled = false;
            BtnLimparConsole.IsEnabled = false;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            TxtConsole.Text = $"Iniciando diagnóstico em {_selected.Modelo} ({_selected.Serial})...\n\n";
            TxtResultsEmpty.Visibility = Visibility.Collapsed;

            // Todos pendentes
            _results.Clear();
            for (int i = 0; i < TestCount; i++)
            {
                _results.Add(new TestResult
                {
                    Nome = TestNames[i],
                    Status = "PENDENTE",
                    StatusBrush = BrushFromHex("#F59E0B"),
                    Detalhe = "Não executado",
                    Saida = string.Empty
                });
            }
            UpdateSummary();

            var sw = System.Diagnostics.Stopwatch.StartNew();

            for (int i = 0; i < TestCount; i++)
            {
                if (token.IsCancellationRequested)
                {
                    _results[i].Status = "PENDENTE";
                    _results[i].StatusBrush = BrushFromHex("#F59E0B");
                    _results[i].Detalhe = "Cancelado";
                    break;
                }

                TestResult result;
                try
                {
                    result = await Task.Run(() => ExecuteTest(i, _selected.Serial), token);
                }
                catch (OperationCanceledException)
                {
                    _results[i].Status = "PENDENTE";
                    _results[i].StatusBrush = BrushFromHex("#F59E0B");
                    _results[i].Detalhe = "Cancelado";
                    continue;
                }
                catch (Exception ex)
                {
                    result = new TestResult
                    {
                        Nome = TestNames[i],
                        Status = "ERRO",
                        StatusBrush = BrushFromHex("#F87171"),
                        Detalhe = "Erro ao executar o teste.",
                        Saida = ex.ToString()
                    };
                }

                _results[i].Status = result.Status;
                _results[i].StatusBrush = result.StatusBrush;
                _results[i].Detalhe = result.Detalhe;
                _results[i].Saida = result.Saida;

                Dispatcher.Invoke(() =>
                {
                    TxtConsole.Text += $"[{result.Status}] {result.Nome}\n{result.Saida}\n\n";
                    UpdateSummary();
                });
            }

            sw.Stop();
            TxtTempo.Text = sw.Elapsed.TotalSeconds.ToString("0.0") + "s";

            _isRunning = false;
            BtnExecutar.IsEnabled = _selected != null;
            BtnParar.IsEnabled = false;
            BtnAtualizarDispositivo.IsEnabled = true;
            BtnLimparConsole.IsEnabled = true;
        }

        private void BtnParar_Click(object sender, RoutedEventArgs e) => PararTestes();
        private void BtnStop_Click(object sender, RoutedEventArgs e) => PararTestes();

        public void PararTestes()
        {
            _cts?.Cancel();
            if (TxtConsole != null)
                TxtConsole.Text += "\n[PENDENTE] Parado pelo usuário.\n";
        }

        private void UpdateSummary()
        {
            int total = _results.Count;
            int pasou = _results.Count(r => r.Status == "PASSOU");
            int fail = _results.Count(r => r.Status == "FALHA" || r.Status == "ERRO");
            int pend = _results.Count(r => r.Status == "PENDENTE");

            if (TxtPasou != null) TxtPasou.Text = pasou.ToString();
            if (TxtFalhas != null) TxtFalhas.Text = fail.ToString();
            if (TxtPendentes != null) TxtPendentes.Text = pend.ToString();
            if (TxtResultsEmpty != null) TxtResultsEmpty.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ListResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isRunning) return;
            if (ListResults.SelectedItem is TestResult r && !string.IsNullOrEmpty(r.Saida))
                TxtConsole.Text = r.Saida;
        }

        // ------------------------------------------------------------------
        // Testes (status PASSOU / PENDENTE / FALHA / ERRO)
        // ------------------------------------------------------------------
        private TestResult ExecuteTest(int index, string serial)
        {
            switch (index)
            {
                case 0:
                {
                    string output = RunShell(serial, "echo TACE_DIAG_OK");
                    bool ok = output.Contains("TACE_DIAG_OK");
                    return MakeResult(index, ok ? "PASSOU" : "FALHA",
                        ok ? "Shell ADB responde." : "Shell não respondeu ou comando falhou.", output);
                }
                case 1:
                {
                    string output = RunShell(serial, "getprop sys.boot_completed");
                    string v = output.Trim();
                    bool ok = v == "1";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA",
                        ok ? "Boot concluído." : $"sys.boot_completed = '{v}' (esperado '1').", output);
                }
                case 2:
                {
                    string output = RunShell(serial, "getprop ro.build.version.release; getprop ro.build.version.sdk; getprop ro.build.date");
                    string release = GetProp(serial, "ro.build.version.release");
                    string sdk = GetProp(serial, "ro.build.version.sdk");
                    string date = GetProp(serial, "ro.build.date");
                    bool ok = !string.IsNullOrEmpty(release) && int.TryParse(sdk, out _);
                    string detail = ok ? $"Android {release} (API {sdk}) — {date}" : "Não foi possível ler a versão do Android.";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA", detail, output);
                }
                case 3:
                {
                    string output = RunShell(serial, "getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.product.device; getprop ro.build.fingerprint");
                    string mfr = GetProp(serial, "ro.product.manufacturer");
                    string model = GetProp(serial, "ro.product.model");
                    string device = GetProp(serial, "ro.product.device");
                    string fp = GetProp(serial, "ro.build.fingerprint");
                    bool ok = !string.IsNullOrEmpty(model);
                    string detail = ok ? $"{mfr} {model} (device: {device})" : "Modelo não informado pelo sistema.";
                    if (ok && !string.IsNullOrEmpty(fp)) detail += $" | fingerprint: {fp}";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA", detail, output);
                }
                case 4:
                {
                    string output = RunShell(serial, "wm size; wm density");
                    string physSize = ExtractLine(output, "Physical size:");
                    string physDensity = ExtractLine(output, "Physical density:");
                    bool ok = physSize.Contains("x") && physDensity.Contains("dpi");
                    string detail = ok ? $"{physSize} | {physDensity}" : "Não foi possível obter resolução/densidade.";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA", detail, output);
                }
                case 5:
                {
                    string output = RunShell(serial, "dumpsys battery");
                    int level = ParseInt(ExtractValue(output, "level:"));
                    string health = ExtractValue(output, "health:");
                    string status = ExtractValue(output, "status:");
                    string temp = ExtractValue(output, "temperature:");
                    string voltage = ExtractValue(output, "voltage:");

                    bool badHealth = health is "3" or "4" or "5" or "6";
                    bool ok = level > 0 && !badHealth;

                    string detail = $"Nível {level}% | health={health} | status={status}";
                    if (!string.IsNullOrEmpty(temp) && temp.All(char.IsDigit))
                        detail += $" | temp={int.Parse(temp) / 10.0:0.0}°C";
                    if (!string.IsNullOrEmpty(voltage)) detail += $" | {voltage}mV";
                    if (!ok && level <= 0) detail += " — bateria sem carga/report inválido.";
                    else if (badHealth) detail += " — saúde da bateria degradada.";

                    string st = !ok && level <= 0 ? "FALHA" : (ok ? "PASSOU" : "PENDENTE");
                    return MakeResult(index, st, detail, output);
                }
                case 6:
                {
                    string output = RunShell(serial, "df /data");
                    double usedPct = -1;
                    foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 5 && p[4].EndsWith("%") && double.TryParse(p[4].TrimEnd('%'), out double parsed))
                        {
                            usedPct = parsed;
                            break;
                        }
                    }
                    bool ok = usedPct >= 0 && usedPct < 90;
                    string st = usedPct < 0 ? "FALHA" : usedPct >= 95 ? "FALHA" : usedPct >= 90 ? "PENDENTE" : "PASSOU";
                    string detail = usedPct >= 0 ? $"Uso do /data: {usedPct}%" : "Não foi possível ler o uso de /data.";
                    return MakeResult(index, st, detail, output);
                }
                case 7:
                {
                    string output = RunShell(serial, "cat /proc/meminfo");
                    long total = ParseMeminfo(output, "MemTotal:");
                    long avail = ParseMeminfo(output, "MemAvailable:");
                    double availPct = total > 0 ? (double)avail / total * 100.0 : 0;
                    bool ok = total > 0 && availPct >= 25;
                    string st = total <= 0 ? "FALHA" : availPct < 10 ? "FALHA" : availPct < 25 ? "PENDENTE" : "PASSOU";
                    string detail = total > 0
                        ? $"MemTotal {total / 1024.0 / 1024.0:0.0} GB | MemAvailable {avail / 1024.0 / 1024.0:0.0} GB ({availPct:0.0}%)"
                        : "Meminfo indisponível.";
                    return MakeResult(index, st, detail, output);
                }
                case 8:
                {
                    string output = RunShell(serial, "getprop ro.product.cpu.abi; getprop ro.product.cpu.abilist; getprop ro.kernel.version");
                    string abi = GetProp(serial, "ro.product.cpu.abi");
                    string abilist = GetProp(serial, "ro.product.cpu.abilist");
                    string kernel = GetProp(serial, "ro.kernel.version");
                    bool ok = !string.IsNullOrEmpty(abi) || !string.IsNullOrEmpty(abilist);
                    string detail = ok ? $"ABI: {(string.IsNullOrEmpty(abi) ? abilist : abi)}" : "ABI não informado.";
                    if (!string.IsNullOrEmpty(kernel)) detail += $" | kernel: {kernel}";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA", detail, output);
                }
                case 9:
                {
                    string output = RunShell(serial, "su -c id");
                    bool rooted = output.Contains("uid=0");
                    // Root não é falha; informativo como PASSOU.
                    string detail = rooted
                        ? "Aparelho raizado (uid=0). Confirme se é esperado para o uso."
                        : "Aparelho não raizado (sem su uid=0).";
                    return MakeResult(index, "PASSOU", detail, output);
                }
                case 10:
                {
                    string output = RunShell(serial, "dumpsys power");
                    string wake = ExtractLine(output, "mWakefulness=").Trim();
                    bool awake = wake.Contains("Wake") || wake.Contains("On");
                    bool asleep = wake.Contains("Asleep") || wake.Contains("Off");
                    string st = awake ? "PASSOU" : "PENDENTE";
                    string detail = awake
                        ? $"Tela despertada ({wake})."
                        : $"Wakefulness: '{wake}' (pode ser normal se a tela estiver desligada).";
                    return MakeResult(index, st, detail, output);
                }
                case 11:
                {
                    string output = RunShell(serial, "settings get global airplane_mode_on");
                    string val = output.Trim();
                    bool ok = val == "0" || val == "1" || val == "null";
                    string detail = ok
                        ? $"airplane_mode_on = {val} (0=desligado, 1=ligado, null=não definido)."
                        : $"Valor inesperado: '{val}'.";
                    return MakeResult(index, ok ? "PASSOU" : "PENDENTE", detail, output);
                }
                default:
                {
                    string output = RunShell(serial, "date");
                    bool ok = !string.IsNullOrWhiteSpace(output) && output.Length > 5;
                    string detail = ok ? $"Data/hora do aparelho: {output.Trim()}" : "Não foi possível obter data/hora.";
                    return MakeResult(index, ok ? "PASSOU" : "FALHA", detail, output);
                }
            }
        }

        private TestResult MakeResult(int index, string status, string detail, string output)
        {
            Brush brush = status switch
            {
                "PASSOU" => BrushFromHex("#22C55E"),
                "FALHA" => BrushFromHex("#EF4446"),
                "ERRO" => BrushFromHex("#F87171"),
                _ => BrushFromHex("#F59E0B")
            };
            return new TestResult
            {
                Nome = TestNames[index],
                Status = status,
                StatusBrush = brush,
                Detalhe = detail,
                Saida = output
            };
        }

        // Atalhos de função (também chamados pelo MainWindow via teclado)
        private void RunTestIndex(int index)
        {
            if (_selected == null || _isRunning) return;
            string serial = _selected.Serial;
            Task.Run(() =>
            {
                var r = ExecuteTest(index, serial);
                Dispatcher.Invoke(() =>
                {
                    for (int k = 0; k < _results.Count; k++)
                    {
                        if (_results[k].Nome == TestNames[index])
                        {
                            _results[k].Status = r.Status;
                            _results[k].StatusBrush = r.StatusBrush;
                            _results[k].Detalhe = r.Detalhe;
                            _results[k].Saida = r.Saida;
                            break;
                        }
                    }
                    TxtConsole.Text += $"[{r.Status}] {r.Nome}\n{r.Saida}\n\n";
                    UpdateSummary();
                });
            });
        }

        public void RunShortcut(int code)
        {
            switch (code)
            {
                case 1: _ = ExecutarTodosAsync(); break;
                case 2: RunTestIndex(7); RunTestIndex(8); AtualizarPerformance(); break;
                case 3: RunTestIndex(4); RunQuick("Touch (getevent)", "getevent -lp 2>&1 | head -n 20"); break;
                case 4: RunQuick("Sensores", "dumpsys sensors 2>&1 | head -n 60"); break;
                case 5: RunTestIndex(5); UpdateBatterySummary(); break;
                case 6: RunQuick("Câmera & Áudio", "dumpsys media.camera; dumpsys audio 2>&1 | head -n 60"); break;
                case 8: RunTestIndex(6); break;
            }
        }

        private void BtnF1_Click(object sender, RoutedEventArgs e) => RunShortcut(1);
        private void BtnF2_Click(object sender, RoutedEventArgs e) => RunShortcut(2);
        private void BtnF3_Click(object sender, RoutedEventArgs e) => RunShortcut(3);
        private void BtnF4_Click(object sender, RoutedEventArgs e) => RunShortcut(4);
        private void BtnF5_Click(object sender, RoutedEventArgs e) => RunShortcut(5);
        private void BtnF6_Click(object sender, RoutedEventArgs e) => RunShortcut(6);
        private void BtnF8_Click(object sender, RoutedEventArgs e) => RunShortcut(8);

        private void RunQuick(string label, string command)
        {
            if (_selected == null) return;
            string serial = _selected.Serial;
            Task.Run(() =>
            {
                string output = RunShell(serial, command);
                Dispatcher.Invoke(() =>
                {
                    TxtConsole.Text += $"\n=== {label} ===\n$ {command}\n{output}\n";
                });
            });
        }

        // ------------------------------------------------------------------
        // Console ADB / Logcat
        // ------------------------------------------------------------------
        private void BtnTabLogcat_Click(object sender, RoutedEventArgs e) { _consoleTab = "logcat"; LoadConsoleTab(); }
        private void BtnTabTerminal_Click(object sender, RoutedEventArgs e) { _consoleTab = "terminal"; TxtCmd.Text = string.Empty; }
        private void BtnTabDumpsys_Click(object sender, RoutedEventArgs e) { _consoleTab = "dumpsys"; TxtCmd.Text = "adb shell dumpsys battery"; LoadConsoleTab(); }
        private void BtnTabProcessos_Click(object sender, RoutedEventArgs e) { _consoleTab = "processos"; TxtCmd.Text = "adb shell ps -A"; LoadConsoleTab(); }

        private void LoadConsoleTab()
        {
            if (_selected == null) return;
            string cmd = _consoleTab switch
            {
                "logcat" => "adb shell logcat -d -t 150",
                "dumpsys" => "adb shell dumpsys battery",
                "processos" => "adb shell ps -A",
                _ => TxtCmd.Text
            };
            RunConsoleCommand(cmd);
        }

        private void BtnEnviar_Click(object sender, RoutedEventArgs e)
        {
            string cmd = _consoleTab == "terminal"
                ? TxtCmd.Text.Trim()
                : (_consoleTab switch
                {
                    "logcat" => "adb shell logcat -d -t 150",
                    "dumpsys" => "adb shell dumpsys battery",
                    "processos" => "adb shell ps -A",
                    _ => TxtCmd.Text.Trim()
                });
            if (string.IsNullOrEmpty(cmd)) return;
            RunConsoleCommand(cmd);
        }

        private void RunConsoleCommand(string cmd)
        {
            if (_selected == null)
            {
                TxtConsole.Text = "Selecione um equipamento primeiro.";
                return;
            }
            string serial = _selected.Serial;
            Task.Run(() =>
            {
                string output = RunShell(serial, cmd);
                Dispatcher.Invoke(() =>
                {
                    TxtConsole.Text += $"\n$ {cmd}\n{output}\n";
                });
            });
        }

        private void BtnLimparConsole_Click(object sender, RoutedEventArgs e)
        {
            TxtConsole.Text = _consoleTab == "terminal"
                ? string.Empty
                : "Console limpo. Clique em uma aba ou em Enviar para recarregar.";
            if (_consoleTab != "terminal") LoadConsoleTab();
        }

        private void BtnExportar_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = Path.Combine(TACEUI.Core.PathHelper.GetRootDirectory(), "logs");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, $"diagnostico_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                File.WriteAllText(file, TxtConsole.Text);
                MessageBox.Show($"Log exportado:\n{file}", "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Falha ao exportar: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ------------------------------------------------------------------
        // Ações rápidas da barra de dispositivo
        // ------------------------------------------------------------------
        private void BtnQuickReboot_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) { MessageBox.Show("Selecione um equipamento.", "Aviso"); return; }
            if (MessageBox.Show($"Reiniciar {_selected.Modelo} ({_selected.Serial})?", "Reiniciar", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            RunConsoleCommand("adb shell reboot");
        }

        private void BtnQuickPrint_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) { MessageBox.Show("Selecione um equipamento.", "Aviso"); return; }
            RunConsoleCommand("adb shell screencap -p /sdcard/TACE_print.png");
            TxtConsole.Text += "\n(dica: imagem salva em /sdcard/TACE_print.png no aparelho)\n";
        }

        private void BtnQuickWifi_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Conexão ADB via Wi-Fi ainda não implementada nesta versão.", "Em desenvolvimento",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnQuickMirror_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Espelhamento (scrcpy) requer configuração adicional. Consulte a ferramenta scrcpy.", "Em desenvolvimento",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Menu lateral
        // ------------------------------------------------------------------
        private void SidebarItem_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;

            foreach (var child in ((StackPanel)btn.Parent).Children.OfType<Button>())
            {
                if (child == btn)
                {
                    child.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x1F, 0x5E));
                    child.Foreground = new SolidColorBrush(Color.FromRgb(0x4E, 0xDE, 0xA3));
                }
                else
                {
                    child.Background = Brushes.Transparent;
                    child.Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB0, 0xC0));
                }
            }

            switch (btn.Tag as string)
            {
                case "terminal":
                    BtnTabTerminal_Click(this, new RoutedEventArgs());
                    break;
                case "logcat":
                    BtnTabLogcat_Click(this, new RoutedEventArgs());
                    break;
                case "bateria":
                    RunTestIndex(5);
                    UpdateBatterySummary();
                    break;
                case "performance":
                    AtualizarPerformance();
                    break;
                case "storage":
                    RunTestIndex(6);
                    break;
                case "tela":
                    RunTestIndex(4);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static string RunShell(string serial, string command, int maxLen = 2048)
        {
            var sb = new StringBuilder(maxLen);
            try
            {
                Engine_RunAdbShell(serial, command, sb, maxLen);
                return sb.ToString();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetProp(string serial, string key) => RunShell(serial, "getprop " + key).Trim();

        private static string ExtractLine(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.Contains(label))
                    return line.Substring(label.Length).Trim();
            return string.Empty;
        }

        private static string ExtractValue(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = line.Trim();
                if (t.StartsWith(label, StringComparison.Ordinal))
                    return t.Substring(label.Length).Trim();
            }
            return string.Empty;
        }

        private static int ParseInt(string s) => int.TryParse(s, out int v) ? v : 0;

        private static long ParseMeminfo(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = line.Trim();
                if (t.StartsWith(label, StringComparison.Ordinal))
                {
                    var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && long.TryParse(parts[1], out long v)) return v;
                }
            }
            return 0;
        }

        private static Brush BrushFromHex(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
}