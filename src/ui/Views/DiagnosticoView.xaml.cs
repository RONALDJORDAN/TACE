using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using TACEUI.Core;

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

        public class CoreBar : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            private double _barHeight = 4;
            public double BarHeight
            {
                get => _barHeight;
                set { _barHeight = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BarHeight))); }
            }
        }

        public class TestResult : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            private string _nome = "", _detalheCurto = "", _detalhe = "", _status = "", _saida = "", _statusGlyph = "";
            private Brush _statusFg = Brushes.Gray, _statusBg = Brushes.Transparent, _statusBorder = Brushes.Gray;

            public string Nome { get => _nome; set { _nome = value; Raise(nameof(Nome)); Raise(nameof(DisplayText)); } }
            public string DetalheCurto { get => _detalheCurto; set { _detalheCurto = value; Raise(nameof(DetalheCurto)); Raise(nameof(DisplayText)); Raise(nameof(DetailSuffix)); } }
            public string Detalhe { get => _detalhe; set { _detalhe = value; Raise(nameof(Detalhe)); } }
            public string Status { get => _status; set { _status = value; Raise(nameof(Status)); } }
            public string Saida { get => _saida; set { _saida = value; Raise(nameof(Saida)); } }
            public string StatusGlyph { get => _statusGlyph; set { _statusGlyph = value; Raise(nameof(StatusGlyph)); } }
            public Brush StatusFg { get => _statusFg; set { _statusFg = value; Raise(nameof(StatusFg)); } }
            public Brush StatusBg { get => _statusBg; set { _statusBg = value; Raise(nameof(StatusBg)); } }
            public Brush StatusBorder { get => _statusBorder; set { _statusBorder = value; Raise(nameof(StatusBorder)); } }
            public string DisplayText => string.IsNullOrWhiteSpace(_detalheCurto) ? _nome : $"{_nome} ({_detalheCurto})";
            public string DetailSuffix => string.IsNullOrWhiteSpace(_detalheCurto) ? string.Empty : $" ({_detalheCurto})";

            private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        }

        private sealed class DeviceSnapshot
        {
            public List<InfoItem> Info { get; } = new();
            public string HeaderName = "";
            public string ConnectionText = "";
            public string BatteryPill = "Status da Bateria: —";
            public string Mac = "";
        }

        private sealed class PerformanceSample
        {
            public double Cpu = -1;
            public List<double> Cores = new();
            public long MemTotalKb;
            public long MemAvailKb;
            public double TempC = -1;
            public double Gpu = -1;
        }

        private static readonly string[] TestNames =
        {
            "Qualidade Conexão ADB",
            "Tela & Touchscreen",
            "Desgaste da Bateria",
            "Estresse de CPU & Frequência",
            "Velocidade Leitura/Escrita",
            "Calibração de Sensores",
            "Áudio & Microfone Loopback",
            "Foco da Câmera & Flash",
            "Teste de GPS & Localização",
            "Latência Bluetooth & Wi-Fi",
            "Motor de Vibração / Háptico",
            "Porta USB Power Delivery"
        };

        private static readonly string[] InfoLabels =
        {
            "Nome do Dispositivo",
            "Marca",
            "Modelo",
            "Número de Série",
            "Endereço MAC (Wi-Fi)",
            "Versão do Android",
            "Processador (CPU)",
            "Memória RAM",
            "Armazenamento",
            "Status Root",
            "Conexão ADB"
        };

        private sealed class ExecucaoItem
        {
            public int Numero { get; set; }
            public string Nome { get; set; } = string.Empty;
            public string Status { get; set; } = string.Empty;
            public string Detalhe { get; set; } = string.Empty;
            public double DuracaoMs { get; set; }
        }

        private const int TestCount = 12;
        private const string StPass = "PASSOU";
        private const string StPend = "PENDENTE";
        private const string StNaoFeito = "NÃO FEITO";
        private const string StFalha = "FALHA";
        private const string StErro = "ERRO";

        private static readonly Brush GreenBrush = BrushFromHex("#22C55E");
        private static readonly Brush TealBrush = BrushFromHex("#2DD4BF");
        private static readonly Brush AmberBrush = BrushFromHex("#F59E0B");
        private static readonly Brush RedBrush = BrushFromHex("#EF4444");
        private static readonly Brush PurpleBrush = BrushFromHex("#A78BFA");
        private static readonly Brush MutedBrush = BrushFromHex("#7C8598");
        private static readonly Brush ConsoleTextBrush = BrushFromHex("#C9D1D9");
        private static readonly Brush ConsoleCyanBrush = BrushFromHex("#38BDF8");
        private static readonly Brush SidebarActiveBg = BrushFromHex("#2A1D4F");

        private static readonly Brush StPassFg = BrushFromHex("#22C55E");
        private static readonly Brush StPassBg = BrushFromHex("#0E2A1E");
        private static readonly Brush StPendFg = BrushFromHex("#F59E0B");
        private static readonly Brush StPendBg = BrushFromHex("#2A2110");
        private static readonly Brush StPendBorder = BrushFromHex("#D97706");
        private static readonly Brush StFailFg = BrushFromHex("#EF4444");
        private static readonly Brush StFailBg = BrushFromHex("#2A1416");
        private static readonly Brush StErrFg = BrushFromHex("#F87171");
        private static readonly Brush StErrBg = BrushFromHex("#2C1618");

        private readonly ObservableCollection<DeviceOption> _devices = new();
        private readonly ObservableCollection<TestResult> _results = new();
        private readonly ObservableCollection<InfoItem> _info = new();
        private readonly ObservableCollection<CoreBar> _coreBars = new();
        private readonly List<double> _tempHistory = new();
        private readonly List<double> _gpuHistory = new();
        private readonly Dictionary<string, (long Busy, long Total)> _lastCpuTimes = new();
        private readonly StringBuilder _consoleBuffer = new();
        private readonly DispatcherTimer _perfTimer;
        private readonly DispatcherTimer _runTimer;
        private Stopwatch? _runStopwatch;
        private TimeSpan? _lastRunDuration;
        private DeviceOption? _selected;
        private CancellationTokenSource? _cts;
        private bool _isRunning;
        private bool _perfBusy;
        private bool _refreshingDevices;
        private bool _suppressSelection;
        private double _cpuMin = 101, _cpuMax = -1;
        private double _ramMin = -1, _ramMax = -1;
        private double _gpuMin = 101, _gpuMax = -1;
        private double _tempMin = 999, _tempMax = -999;
        private DiagnosticoStorage.DeviceFolder? _deviceFolder;
        private string _deviceFolderSerial = string.Empty;

        public DiagnosticoView()
        {
            InitializeComponent();
            ListResults.ItemsSource = _results;
            ListInfo.ItemsSource = _info;
            CoreBars.ItemsSource = _coreBars;
            CmbDispositivo.ItemsSource = _devices;

            for (int i = 0; i < 8; i++) _coreBars.Add(new CoreBar { BarHeight = 4 });
            SetInfoPlaceholders();
            ResetResults("Não executado");
            UpdateSidebarHighlight(BtnSidebarDashboard);
            SetRing(RingCpu, 0);
            SetRing(RingRam, 0);
            SetRing(RingGpu, 0);
            DrawLineChart(GpuChart, Array.Empty<double>(), 0, 100, "#38BDF8", "#3338BDF8");
            DrawLineChart(TmpChart, Array.Empty<double>(), 20, 50, "#2DD4BF", "#332DD4BF");
            AppendConsole("Selecione um equipamento para iniciar o diagnóstico.", MutedBrush);

            _perfTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _perfTimer.Tick += PerfTimer_Tick;
            _runTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _runTimer.Tick += (s, e) => UpdateRunButtonText();

            InicializarSubpaginas();

            Loaded += OnViewLoaded;
            Unloaded += OnViewUnloaded;
        }

        private async void OnViewLoaded(object sender, RoutedEventArgs e)
        {
            if (_cfgAutoRefresh) _perfTimer.Start();
            await AtualizarDispositivosAsync();
        }

        private void OnViewUnloaded(object sender, RoutedEventArgs e) => _perfTimer.Stop();

        private async void PerfTimer_Tick(object? sender, EventArgs e)
        {
            if (!_cfgAutoRefresh || _activePage != PageDashboard) return;
            await AtualizarPerformanceAsync();
        }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------
        // Dispositivos / informacoes
        // ------------------------------------------------------------------
        private async Task AtualizarDispositivosAsync()
        {
            if (_refreshingDevices) return;
            _refreshingDevices = true;
            try
            {
                List<DeviceOption> list;
                try
                {
                    list = await Task.Run(() =>
                    {
                        Engine_RefreshDevices();
                        int count = Engine_GetDeviceCount();
                        var res = new List<DeviceOption>();
                        for (int i = 0; i < count; i++)
                        {
                            var dev = new AdbDevice();
                            Engine_GetDevice(i, ref dev);
                            if (dev.authorized != 1) continue;
                            if (string.IsNullOrWhiteSpace(dev.serial)) continue;
                            string ver = !string.IsNullOrEmpty(dev.android_version)
                                ? $"Android {dev.android_version}"
                                : (!string.IsNullOrEmpty(dev.api_level) ? $"API {dev.api_level}" : "—");
                            res.Add(new DeviceOption
                            {
                                Serial = dev.serial.Trim(),
                                Modelo = string.IsNullOrWhiteSpace(dev.model) ? "Dispositivo" : dev.model.Trim(),
                                Fabricante = (dev.manufacturer ?? string.Empty).Trim(),
                                Versao = ver,
                                MAC = (dev.mac ?? string.Empty).Trim(),
                                USBPort = (dev.usb_port ?? string.Empty).Trim(),
                                Autorizado = dev.authorized
                            });
                        }
                        return res;
                    });
                }
                catch (Exception ex)
                {
                    AppendConsole("Falha ao consultar dispositivos: " + ex.Message, RedBrush);
                    return;
                }

                string prevSerial = _selected?.Serial ?? string.Empty;
                _suppressSelection = true;
                _devices.Clear();
                foreach (var d in list) _devices.Add(d);
                CmbDispositivo.Visibility = _devices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                if (_devices.Count > 0)
                {
                    int idx = 0;
                    for (int i = 0; i < _devices.Count; i++)
                    {
                        if (_devices[i].Serial == prevSerial) { idx = i; break; }
                    }
                    CmbDispositivo.SelectedIndex = idx;
                    _selected = _devices[idx];
                }
                else
                {
                    CmbDispositivo.SelectedIndex = -1;
                    _selected = null;
                }
                _suppressSelection = false;

                if (_selected != null)
                {
                    BtnExecutar.IsEnabled = !_isRunning;
                    await CarregarDadosDispositivoAsync();
                }
                else
                {
                    BtnExecutar.IsEnabled = !_isRunning;
                    DeviceDot.Fill = BrushFromHex("#6B7280");
                    TxtConnDevice.Text = "Nenhum dispositivo conectado";
                    TxtConnSub.Text = "(Conecte um tablet via USB e autorize o ADB)";
                    TxtConnSub.Foreground = AmberBrush;
                    SetInfoPlaceholders();
                    _deviceFolder = null;
                    _deviceFolderSerial = string.Empty;
                    TxtBatteryPill.Text = "Status da Bateria: —";
                    ResetPerformanceUi();
                    AtualizarCabecalhoPagina();
                    if (_activePage != PageDashboard) await RecarregarPaginaAtivaAsync();
                }
            }
            finally
            {
                _refreshingDevices = false;
            }
        }

        private async void CmbDispositivo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            var sel = CmbDispositivo.SelectedItem as DeviceOption;
            _selected = sel;
            if (sel == null)
            {
                BtnExecutar.IsEnabled = !_isRunning;
                return;
            }
            BtnExecutar.IsEnabled = !_isRunning;
            await CarregarDadosDispositivoAsync();
        }

        private async Task CarregarDadosDispositivoAsync()
        {
            var sel = _selected;
            if (sel == null) return;

            DeviceSnapshot snap;
            try
            {
                snap = await Task.Run(() => ColetarSnapshot(sel));
            }
            catch (Exception ex)
            {
                AppendConsole("Falha ao ler informações do aparelho: " + ex.Message, RedBrush);
                return;
            }

            if (_selected == null || _selected.Serial != sel.Serial) return;

            if (MacCaptureService.MacValido(snap.Mac)) sel.MAC = snap.Mac;

            _info.Clear();
            foreach (var item in snap.Info) _info.Add(item);

            TxtConnDevice.Text = $"Dispositivo Conectado: {snap.HeaderName}";
            TxtConnSub.Text = $"({snap.ConnectionText})";
            TxtConnSub.Foreground = GreenBrush;
            DeviceDot.Fill = GreenBrush;
            TxtBatteryPill.Text = snap.BatteryPill;

            _cpuMin = 101; _cpuMax = -1;
            _ramMin = -1; _ramMax = -1;
            _gpuMin = 101; _gpuMax = -1;
            _tempMin = 999; _tempMax = -999;
            _lastCpuTimes.Clear();
            _tempHistory.Clear();
            _gpuHistory.Clear();

            var folder = await Task.Run(() => DiagnosticoStorage.AbrirPastaAparelho(
                sel.Modelo, sel.Serial, snap.Mac, ConstruirPerfilAparelho(sel, snap)));
            if (_selected == null || _selected.Serial != sel.Serial) return;
            _deviceFolder = folder;
            _deviceFolderSerial = sel.Serial;

            await AtualizarPerformanceAsync();
            AtualizarCabecalhoPagina();
            if (_activePage != PageDashboard) await RecarregarPaginaAtivaAsync();
        }

        private void SetInfoPlaceholders()
        {
            _info.Clear();
            foreach (var label in InfoLabels)
                _info.Add(new InfoItem { Label = label, Value = "—" });
        }

        private static string ConstruirPerfilAparelho(DeviceOption sel, DeviceSnapshot snap)
            => ConstruirPerfilAparelho(sel, snap.Mac, snap.Info);

        private static DeviceSnapshot ColetarSnapshot(DeviceOption sel)
        {
            var s = new DeviceSnapshot();
            string serial = sel.Serial;
            string model = string.IsNullOrWhiteSpace(sel.Modelo) ? "Dispositivo" : sel.Modelo.Trim();
            string brand = Capitalize(sel.Fabricante);
            string market = GetProp(serial, "ro.product.market_name");
            if (string.IsNullOrWhiteSpace(market)) market = GetProp(serial, "ro.product.vendor.market_name");
            market = market.Trim();
            if (market.Equals(model, StringComparison.OrdinalIgnoreCase)) market = string.Empty;

            string deviceName;
            if (market.Length > 0)
            {
                deviceName = brand.Length > 0 && !market.StartsWith(brand, StringComparison.OrdinalIgnoreCase)
                    ? $"{brand} {market}"
                    : market;
            }
            else
            {
                deviceName = brand.Length > 0 ? $"{brand} {model}" : model;
            }
            s.HeaderName = market.Length > 0 && !deviceName.Contains(model, StringComparison.OrdinalIgnoreCase)
                ? $"{deviceName} • {model}"
                : deviceName;

            string usb = (sel.USBPort ?? string.Empty).Trim();
            s.ConnectionText = usb.Length > 0 ? $"USB {usb} • ADB AUTORIZADO" : "USB • ADB AUTORIZADO";
            string mac = MacCaptureService.MacValido(sel.MAC) ? sel.MAC.Trim() : "—";
            if (mac == "—")
            {
                try
                {
                    var dbDev = SQLiteDatabaseManager.BuscarPorSerial(serial);
                    if (dbDev != null && MacCaptureService.MacValido(dbDev.MAC)) mac = dbDev.MAC.Trim();
                }
                catch { }
            }
            if (mac == "—")
            {
                try
                {
                    MacCaptureService.GarantirMacRegistrado(serial, model, sel.MAC);
                    var dbDev = SQLiteDatabaseManager.BuscarPorSerial(serial);
                    if (dbDev != null && MacCaptureService.MacValido(dbDev.MAC)) mac = dbDev.MAC.Trim();
                }
                catch { }
            }
            s.Mac = mac == "—" ? string.Empty : mac;

            string release = GetProp(serial, "ro.build.version.release");
            string sdk = GetProp(serial, "ro.build.version.sdk");
            string androidVer = !string.IsNullOrWhiteSpace(release)
                ? $"Android {release} (API {sdk})"
                : (string.IsNullOrWhiteSpace(sel.Versao) ? "—" : sel.Versao);

            string soc = GetProp(serial, "ro.soc.model");
            if (string.IsNullOrWhiteSpace(soc)) soc = GetProp(serial, "ro.board.platform");
            if (string.IsNullOrWhiteSpace(soc)) soc = GetProp(serial, "ro.hardware");
            int cores = CountCpuProcessors(RunShell(serial, "cat /proc/cpuinfo", 8192));
            string coreWord = cores switch
            {
                8 => "Octa-Core",
                6 => "Hexa-Core",
                4 => "Quad-Core",
                2 => "Dual-Core",
                _ => cores > 0 ? $"{cores} núcleos" : string.Empty
            };
            string cpuText = soc.Length > 0
                ? (coreWord.Length > 0 ? $"{soc} {coreWord}" : soc)
                : (coreWord.Length > 0 ? coreWord : "—");

            string mem = RunShell(serial, "cat /proc/meminfo", 4096);
            long memTotal = ParseMeminfo(mem, "MemTotal:");
            long memAvail = ParseMeminfo(mem, "MemAvailable:");
            string ramText = "—";
            if (memTotal > 0)
            {
                double totalGb = memTotal / 1024.0 / 1024.0;
                double usedGb = (memTotal - memAvail) / 1024.0 / 1024.0;
                ramText = $"{totalGb:0.#} GB ({usedGb:0.0} GB em uso)";
            }

            var df = ParseDfKb(RunShell(serial, "df -k /data", 4096));
            string storageText = df.Ok ? $"{df.TotalGb:0} GB ({df.UsedGb:0.0} GB em uso)" : "—";

            string su = RunShell(serial, "su -c id", 256);
            bool rooted = su.Contains("uid=0", StringComparison.Ordinal);
            string buildType = GetProp(serial, "ro.build.type");
            if (string.IsNullOrWhiteSpace(buildType)) buildType = "user";
            string rootText = rooted
                ? "Sim (uid=0)"
                : $"Não ({(buildType.Equals("user", StringComparison.OrdinalIgnoreCase) ? "User Build" : buildType)})";

            string connValue = usb.Length > 0 ? $"USB {usb} • Autorizado" : "USB • Autorizado";

            s.Info.Add(new InfoItem { Label = "Nome do Dispositivo", Value = deviceName });
            s.Info.Add(new InfoItem { Label = "Marca", Value = brand.Length > 0 ? brand : "—" });
            s.Info.Add(new InfoItem { Label = "Modelo", Value = model });
            s.Info.Add(new InfoItem { Label = "Número de Série", Value = serial });
            s.Info.Add(new InfoItem { Label = "Endereço MAC (Wi-Fi)", Value = mac });
            s.Info.Add(new InfoItem { Label = "Versão do Android", Value = androidVer });
            s.Info.Add(new InfoItem { Label = "Processador (CPU)", Value = cpuText });
            s.Info.Add(new InfoItem { Label = "Memória RAM", Value = ramText });
            s.Info.Add(new InfoItem { Label = "Armazenamento", Value = storageText });
            s.Info.Add(new InfoItem { Label = "Status Root", Value = rootText });
            s.Info.Add(new InfoItem { Label = "Conexão ADB", Value = connValue });

            string bat = RunShell(serial, "dumpsys battery", 4096);
            int level = ParseInt(ExtractValue(bat, "level:"));
            string health = ExtractValue(bat, "health:");
            string voltageRaw = ExtractValue(bat, "voltage:");
            string healthText = MapBatteryHealth(health);
            string voltText = "—";
            if (long.TryParse(voltageRaw, NumberStyles.Integer, Inv, out long mv))
                voltText = (mv / 1000.0).ToString("0.00", Inv) + "V";
            string cyclesRaw = RunShell(serial, "cat /sys/class/power_supply/battery/cycle_count 2>/dev/null", 128).Trim();
            string cycles = cyclesRaw.Length > 0 && cyclesRaw.All(char.IsDigit) ? cyclesRaw : "—";
            if (level > 0 || !string.IsNullOrEmpty(health))
                s.BatteryPill = $"Status da Bateria: {level}% | Saúde: {healthText} | Ciclos: {cycles} | {voltText}";

            return s;
        }

        private static string Capitalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string v = value.Trim();
            return char.ToUpper(v[0], Inv) + v.Substring(1);
        }

        private static string MapBatteryHealth(string code) => code switch
        {
            "2" => "Boa",
            "3" => "Superaquecida",
            "4" => "Desgastada",
            "5" => "Sobretensão",
            "6" => "Fria",
            "7" => "Carregando",
            _ => string.IsNullOrEmpty(code) ? "—" : $"Código {code}"
        };

        private static (bool Ok, double TotalGb, double UsedGb) ParseDfKb(string df)
        {
            foreach (var line in df.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 5 && p[4].EndsWith("%", StringComparison.Ordinal)
                    && long.TryParse(p[1], NumberStyles.Integer, Inv, out long totalKb)
                    && long.TryParse(p[2], NumberStyles.Integer, Inv, out long usedKb))
                {
                    return (true, totalKb / 1024.0 / 1024.0, usedKb / 1024.0 / 1024.0);
                }
            }
            return (false, 0, 0);
        }

        private static int CountCpuProcessors(string cpuinfo)
        {
            int n = 0;
            foreach (var line in cpuinfo.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.TrimStart().StartsWith("processor", StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }
        // ------------------------------------------------------------------
        // Desempenho em tempo real
        // ------------------------------------------------------------------
        private static readonly Brush OkGreen = BrushFromHex("#34D399");

        private async Task AtualizarPerformanceAsync()
        {
            if (_perfBusy || _isRunning) return;
            var sel = _selected;
            if (sel == null) return;
            string serial = sel.Serial;
            _perfBusy = true;
            try
            {
                var sample = await Task.Run(() => ColetarPerformance(serial));
                if (_selected == null || _selected.Serial != serial) return;
                AplicarPerformance(sample);
            }
            catch
            {
            }
            finally
            {
                _perfBusy = false;
            }
        }

        private PerformanceSample ColetarPerformance(string serial)
        {
            var sample = new PerformanceSample();
            string cmd =
                "echo @@CPU; dumpsys cpuinfo 2>/dev/null | head -n 40; " +
                "echo @@STAT; cat /proc/stat 2>/dev/null; " +
                "echo @@MEM; cat /proc/meminfo 2>/dev/null; " +
                "echo @@TEMP; cat /sys/class/thermal/thermal_zone0/temp 2>/dev/null; " +
                "echo @@TH; dumpsys thermalservice 2>/dev/null | grep -m 1 Temperature:; " +
                "echo @@GPU; cat /sys/class/kgsl/kgsl-3d0/gpu_busy_percentage 2>/dev/null; cat /sys/kernel/gpu/gpu_busy 2>/dev/null";
            string raw = RunShell(serial, cmd, 16384);

            sample.Cpu = ParseCpuTotal(Section(raw, "@@CPU"));
            sample.Cores = ParsePerCore(Section(raw, "@@STAT"), sample.Cpu);
            string memSec = Section(raw, "@@MEM");
            sample.MemTotalKb = ParseMeminfo(memSec, "MemTotal:");
            sample.MemAvailKb = ParseMeminfo(memSec, "MemAvailable:");
            sample.TempC = ParseTemperature(Section(raw, "@@TEMP"), Section(raw, "@@TH"));
            sample.Gpu = ParseGpu(Section(raw, "@@GPU"));
            return sample;
        }

        private static string Section(string text, string marker)
        {
            int idx = text.IndexOf(marker, StringComparison.Ordinal);
            if (idx < 0) return string.Empty;
            int start = idx + marker.Length;
            int next = text.IndexOf("@@", start, StringComparison.Ordinal);
            return (next < 0 ? text.Substring(start) : text.Substring(start, next - start)).Trim();
        }

        private static double ParseCpuTotal(string text)
        {
            foreach (var rawLine in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("TOTAL:", StringComparison.OrdinalIgnoreCase)) continue;
                int idx = line.IndexOf('%');
                if (idx <= 0) continue;
                var tokens = line.Substring(0, idx).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length > 0 && double.TryParse(tokens[tokens.Length - 1], NumberStyles.Float, Inv, out double v))
                    return v;
            }
            return -1;
        }

        private List<double> ParsePerCore(string statText, double fallback)
        {
            var pcts = new List<double>();
            foreach (var rawLine in statText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("cpu", StringComparison.Ordinal)) continue;
                var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 5 || p[0].Length <= 3) continue;
                long total = 0, idle = 0;
                for (int i = 1; i < p.Length; i++)
                {
                    if (!long.TryParse(p[i], NumberStyles.Integer, Inv, out long val)) continue;
                    total += val;
                    if (i == 4 || i == 5) idle += val;
                }
                long busy = total - idle;
                double pct = fallback >= 0 ? fallback : 0;
                if (_lastCpuTimes.TryGetValue(p[0], out var prev))
                {
                    long dTotal = total - prev.Total;
                    long dBusy = busy - prev.Busy;
                    if (dTotal > 0) pct = Math.Max(0, Math.Min(100, 100.0 * dBusy / dTotal));
                }
                _lastCpuTimes[p[0]] = (busy, total);
                pcts.Add(pct);
            }
            return pcts;
        }

        private static double ParseTemperature(string tempSec, string thSec)
        {
            string t = tempSec.Trim();
            if (double.TryParse(t, NumberStyles.Float, Inv, out double raw) && raw > -50)
            {
                if (raw > 150) raw /= 1000.0;
                if (raw > -50 && raw < 150) return raw;
            }
            foreach (var line in thSec.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int idx = line.IndexOf("Temperature:", StringComparison.Ordinal);
                if (idx < 0) continue;
                string v = line.Substring(idx + "Temperature:".Length).Trim().Split(' ')[0];
                if (double.TryParse(v, NumberStyles.Float, Inv, out double val) && val > -50 && val < 150)
                    return val;
            }
            return -1;
        }

        private static double ParseGpu(string gpuSec)
        {
            foreach (var line in gpuSec.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (double.TryParse(t, NumberStyles.Float, Inv, out double v))
                {
                    if (v < 0) continue;
                    if (v > 100) return 100;
                    return v;
                }
            }
            return -1;
        }

        private void AplicarPerformance(PerformanceSample s)
        {
            if (s.Cpu >= 0)
            {
                _cpuMin = Math.Min(_cpuMin, s.Cpu);
                _cpuMax = Math.Max(_cpuMax, s.Cpu);
                SetRing(RingCpu, s.Cpu);
                TxtCpuPct.Text = $"{s.Cpu:0}%";
                TxtCpuMinMax.Text = $"Mín: {_cpuMin:0}% | Máx: {_cpuMax:0}%";
            }

            if (s.Cores.Count > 0) UpdateCoreBars(s.Cores);

            if (s.MemTotalKb > 0)
            {
                double totalGb = s.MemTotalKb / 1024.0 / 1024.0;
                double usedGb = (s.MemTotalKb - s.MemAvailKb) / 1024.0 / 1024.0;
                if (usedGb < 0) usedGb = 0;
                double usedPct = Math.Max(0, Math.Min(100, usedGb / totalGb * 100.0));
                if (_ramMin < 0 || usedGb < _ramMin) _ramMin = usedGb;
                if (usedGb > _ramMax) _ramMax = usedGb;
                SetRing(RingRam, usedPct);
                TxtRamUsed.Text = $"{usedGb:0.0} GB";
                TxtRamTotal.Text = $"/ {totalGb:0.0} GB";
                TxtRamDetail.Text = $"{usedGb:0.0} GB / {totalGb:0.0} GB ({usedPct:0}%)";
                TxtRamMinMax.Text = $"Mín: {_ramMin:0.0} GB | Máx: {_ramMax:0.0} GB";
            }

            if (s.Gpu >= 0)
            {
                _gpuMin = Math.Min(_gpuMin, s.Gpu);
                _gpuMax = Math.Max(_gpuMax, s.Gpu);
                SetRing(RingGpu, s.Gpu);
                TxtGpuPct.Text = $"{s.Gpu:0}%";
                TxtGpuMinMax.Text = $"Mín: {_gpuMin:0}% | Máx: {_gpuMax:0}%";
                _gpuHistory.Add(s.Gpu);
                if (_gpuHistory.Count > 60) _gpuHistory.RemoveAt(0);
                DrawLineChart(GpuChart, _gpuHistory, 0, 100, "#38BDF8", "#3338BDF8");
            }
            else
            {
                TxtGpuPct.Text = "—";
                TxtGpuMinMax.Text = "Mín: — | Máx: —";
                DrawLineChart(GpuChart, Array.Empty<double>(), 0, 100, "#38BDF8", "#3338BDF8");
            }

            if (s.TempC > 0)
            {
                _tempHistory.Add(s.TempC);
                if (_tempHistory.Count > 60) _tempHistory.RemoveAt(0);

                string status;
                Brush statusBrush;
                if (s.TempC >= 41.5) { status = "CRÍTICO"; statusBrush = StErrFg; }
                else if (s.TempC >= 38) { status = "ALTO"; statusBrush = StPendFg; }
                else { status = "NORMAL"; statusBrush = OkGreen; }

                TxtTempLine.Text = $"{s.TempC:0.0}°C • {status}";
                TxtTempLine.Foreground = statusBrush;
                if (s.TempC < _tempMin) _tempMin = s.TempC;
                if (s.TempC > _tempMax) _tempMax = s.TempC;
                TxtTempLimits.Text = $"(Mín {_tempMin:0.0}°C | Máx {_tempMax:0.0}°C)";
                bool throttling = s.TempC >= 41.5;
                TxtThrottleStatus.Text = throttling ? "CPU Throttling: ATIVO" : "CPU Throttling: INATIVO";
                TxtThrottleStatus.Foreground = throttling ? StErrFg : OkGreen;
                double stability = 100 - Math.Max(0, Math.Min(100, (s.TempC - 32.0) / (41.5 - 32.0) * 100.0));
                TxtStability.Text = $"({stability:0}% Estabilidade)";
                DrawLineChart(TmpChart, _tempHistory, 20, 50, "#2DD4BF", "#332DD4BF");
            }
        }

        private void ResetPerformanceUi()
        {
            SetRing(RingCpu, 0);
            SetRing(RingRam, 0);
            SetRing(RingGpu, 0);
            TxtCpuPct.Text = "—";
            TxtCpuMinMax.Text = "Mín: — | Máx: —";
            TxtCpuCores.Text = "—";
            TxtRamUsed.Text = "—";
            TxtRamTotal.Text = "/ — GB";
            TxtRamDetail.Text = "— / —";
            TxtRamMinMax.Text = "Mín: — | Máx: —";
            TxtGpuPct.Text = "—";
            TxtGpuMinMax.Text = "Mín: — | Máx: —";
            TxtTempLine.Text = "— °C • —";
            TxtTempLine.Foreground = OkGreen;
            TxtTempLimits.Text = "(Mín — | Máx —)";
            TxtThrottleStatus.Text = "CPU Throttling: —";
            TxtThrottleStatus.Foreground = OkGreen;
            TxtStability.Text = "(—% Estabilidade)";
            _tempHistory.Clear();
            _gpuHistory.Clear();
            _lastCpuTimes.Clear();
            _cpuMin = 101; _cpuMax = -1;
            _ramMin = -1; _ramMax = -1;
            _gpuMin = 101; _gpuMax = -1;
            _tempMin = 999; _tempMax = -999;
            foreach (var bar in _coreBars) bar.BarHeight = 4;
            DrawLineChart(GpuChart, Array.Empty<double>(), 0, 100, "#38BDF8", "#3338BDF8");
            DrawLineChart(TmpChart, Array.Empty<double>(), 20, 50, "#2DD4BF", "#332DD4BF");
        }

        private void UpdateCoreBars(IReadOnlyList<double> pcts)
        {
            int count = Math.Max(1, Math.Min(pcts.Count, 16));
            while (_coreBars.Count > count) _coreBars.RemoveAt(_coreBars.Count - 1);
            while (_coreBars.Count < count) _coreBars.Add(new CoreBar { BarHeight = 4 });
            for (int i = 0; i < count; i++)
            {
                double p = Math.Max(0, Math.Min(100, pcts[i]));
                _coreBars[i].BarHeight = 4 + p / 100.0 * 32.0;
            }
            TxtCpuCores.Text = $"{count} Cores";
        }

        private static void SetRing(Ellipse ring, double pct)
        {
            double thickness = ring.StrokeThickness > 0 ? ring.StrokeThickness : 9;
            double size = double.IsNaN(ring.Width) ? 108 : ring.Width;
            double radius = (size - thickness) / 2.0;
            double circumferenceUnits = 2 * Math.PI * radius / thickness;
            double frac = Math.Max(0, Math.Min(100, pct)) / 100.0;
            double dash = Math.Max(0.001, frac * circumferenceUnits);
            ring.StrokeDashArray = new DoubleCollection { dash, circumferenceUnits };
        }

        private static void DrawLineChart(Canvas canvas, IReadOnlyList<double> values, double min, double max, string lineHex, string fillHex)
        {
            canvas.Children.Clear();
            double w = canvas.ActualWidth;
            double h = canvas.ActualHeight;
            if (double.IsNaN(w) || w < 10) w = 300;
            if (double.IsNaN(h) || h < 10) h = 80;

            Brush grid = BrushFromHex("#1B2230");
            for (int i = 1; i < 4; i++)
            {
                double y = h * i / 4.0;
                canvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = w, Y2 = y, Stroke = grid, StrokeThickness = 1 });
                double x = w * i / 4.0;
                canvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = h, Stroke = grid, StrokeThickness = 1 });
            }

            if (values.Count < 2) return;
            var pts = new PointCollection();
            double range = max - min;
            if (range <= 0) range = 1;
            for (int i = 0; i < values.Count; i++)
            {
                double x = (double)i / (values.Count - 1) * w;
                double v = Math.Max(min, Math.Min(max, values[i]));
                double y = h - (v - min) / range * h;
                pts.Add(new Point(x, y));
            }

            if (fillHex.Length > 0)
            {
                var area = new PointCollection(pts);
                area.Add(new Point(pts[pts.Count - 1].X, h));
                area.Add(new Point(pts[0].X, h));
                canvas.Children.Add(new Polygon { Fill = BrushFromHex(fillHex), Points = area });
            }
            canvas.Children.Add(new Polyline { Stroke = BrushFromHex(lineHex), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, Points = pts });
        }

        private void TmpChart_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is Canvas canvas)
                DrawLineChart(canvas, _tempHistory, 20, 50, "#2DD4BF", "#332DD4BF");
        }

        private void GpuChart_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is Canvas canvas)
                DrawLineChart(canvas, _gpuHistory, 0, 100, "#38BDF8", "#3338BDF8");
        }
        // ------------------------------------------------------------------
        // Execucao dos testes
        // ------------------------------------------------------------------
        private async void BtnExecutar_Click(object sender, RoutedEventArgs e) => await ExecutarTodosAsync();

        private async Task ExecutarTodosAsync()
        {
            var sel = _selected;
            if (sel == null)
            {
                AppendConsole("Nenhum dispositivo conectado. Conecte um tablet via USB e autorize o ADB.", AmberBrush);
                return;
            }
            if (_isRunning) return;
            string serial = sel.Serial;
            string usb = sel.USBPort ?? string.Empty;
            var folder = ObterOuCriarPastaAparelho(sel);
            string execId = "COMP-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv);
            var execucoes = new List<ExecucaoItem>();

            _isRunning = true;
            UpdateRunState(true);
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            ClearConsole();
            AppendConsole($"Iniciando diagnóstico em {sel.Modelo} ({serial})...", ConsoleCyanBrush);
            ResetResults("Aguardando...");

            var sw = Stopwatch.StartNew();
            _runStopwatch = sw;
            _runTimer.Start();
            UpdateRunButtonText();

            try
            {
                for (int i = 0; i < TestCount; i++)
                {
                    if (token.IsCancellationRequested)
                    {
                        MarkRemainingPending(i, "Cancelado");
                        break;
                    }

                    var testSw = Stopwatch.StartNew();
                    TestResult result;
                    try
                    {
                        result = await Task.Run(() => ExecuteTest(i, serial, usb), token);
                    }
                    catch (OperationCanceledException)
                    {
                        MarkRemainingPending(i, "Cancelado");
                        break;
                    }
                    catch (Exception ex)
                    {
                        result = MakeErroResult(i, ex);
                    }
                    testSw.Stop();

                    if (i < _results.Count) CopyResult(_results[i], result);
                    AppendConsole($"[{result.Status}] {result.DisplayText}", result.StatusFg);
                    AppendConsoleBlock(result.Saida);

                    var item = new ExecucaoItem
                    {
                        Numero = i + 1,
                        Nome = result.Nome,
                        Status = result.Status,
                        Detalhe = result.Detalhe,
                        DuracaoMs = testSw.Elapsed.TotalMilliseconds
                    };
                    execucoes.Add(item);
                    DiagnosticoStorage.RegistrarTeste(folder, execId, "COMPLETO",
                        result.Nome, result.Status, result.Detalhe, item.DuracaoMs);
                }
            }
            finally
            {
                sw.Stop();
                _lastRunDuration = sw.Elapsed;
                _runStopwatch = null;
                _runTimer.Stop();
                _isRunning = false;
                UpdateRunState(false);
                AppendConsole($"Diagnóstico finalizado em {sw.Elapsed.TotalSeconds:0.0}s.", ConsoleCyanBrush);
                try
                {
                    DiagnosticoStorage.SalvarEstadoAtual(folder, ColetarEstadoAtual());
                    string sessao = DiagnosticoStorage.SalvarSessao(folder, execId, "completo",
                        MontarRelatorioSessao(sel, folder, execId, "DIAGNOSTICO COMPLETO", sw.Elapsed, execucoes, _results));
                    AppendConsole("Registros do aparelho salvos em: " + folder.Pasta, ConsoleCyanBrush);
                    if (!string.IsNullOrWhiteSpace(sessao))
                        AppendConsole("Relatório da execução: " + sessao, MutedBrush);
                }
                catch (Exception ex)
                {
                    AppendConsole("Falha ao salvar registros: " + ex.Message, AmberBrush);
                }
            }
        }

        private List<(int Numero, string Nome, string Status, string Detalhe)> ColetarEstadoAtual()
        {
            var lista = new List<(int Numero, string Nome, string Status, string Detalhe)>();
            for (int i = 0; i < _results.Count; i++)
            {
                var r = _results[i];
                lista.Add((i + 1, r.Nome, r.Status, r.Detalhe));
            }
            return lista;
        }

        private DiagnosticoStorage.DeviceFolder ObterOuCriarPastaAparelho(DeviceOption sel)
        {
            if (_deviceFolder != null && _deviceFolderSerial == sel.Serial) return _deviceFolder;
            string mac = ResolverMacAtual(sel, _info);
            var folder = DiagnosticoStorage.AbrirPastaAparelho(sel.Modelo, sel.Serial, mac,
                ConstruirPerfilAparelho(sel, mac, _info));
            if (_selected != null && _selected.Serial == sel.Serial)
            {
                _deviceFolder = folder;
                _deviceFolderSerial = sel.Serial;
            }
            return folder;
        }

        private static string ResolverMacAtual(DeviceOption sel, IEnumerable<InfoItem>? info = null)
        {
            if (MacCaptureService.MacValido(sel.MAC)) return sel.MAC.Trim();
            if (info != null)
            {
                var item = info.FirstOrDefault(i => i.Label.StartsWith("Endereço MAC", StringComparison.Ordinal));
                if (item != null && MacCaptureService.MacValido(item.Value)) return item.Value.Trim();
            }
            try
            {
                var dbDev = SQLiteDatabaseManager.BuscarPorSerial(sel.Serial);
                if (dbDev != null && MacCaptureService.MacValido(dbDev.MAC)) return dbDev.MAC.Trim();
            }
            catch { }
            return string.Empty;
        }

        private static string ConstruirPerfilAparelho(DeviceOption sel, string mac, IEnumerable<InfoItem> info)
        {
            var sb = new StringBuilder();
            sb.AppendLine("TACE - Perfil do Aparelho");
            sb.AppendLine("Atualizado em : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            sb.AppendLine("Modelo        : " + sel.Modelo);
            sb.AppendLine("Serial        : " + sel.Serial);
            sb.AppendLine("MAC           : " + (string.IsNullOrWhiteSpace(mac) ? "—" : mac));
            sb.AppendLine(new string('-', 64));
            foreach (var item in info)
                sb.AppendLine($"{item.Label}: {item.Value}");
            return sb.ToString();
        }

        private static void AppendCabecalhoRelatorio(StringBuilder sb, DeviceOption sel,
            DiagnosticoStorage.DeviceFolder folder, string execId, string tipo, TimeSpan duracao)
        {
            sb.AppendLine("TACE - Relatório de Diagnóstico");
            sb.AppendLine("Execução   : " + execId);
            sb.AppendLine("Tipo       : " + tipo);
            sb.AppendLine("Data/Hora  : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            sb.AppendLine("Aparelho   : " + sel.Modelo +
                          (string.IsNullOrWhiteSpace(sel.Fabricante) ? string.Empty : " (" + sel.Fabricante + ")"));
            sb.AppendLine("Serial     : " + folder.Serial);
            sb.AppendLine("MAC        : " + folder.MAC);
            sb.AppendLine("Duração    : " + duracao.TotalSeconds.ToString("0.0", Inv) + "s");
            sb.AppendLine("Pasta      : " + folder.Pasta);
            sb.AppendLine(new string('=', 72));
        }

        private static string MontarRelatorioSessao(DeviceOption sel, DiagnosticoStorage.DeviceFolder folder,
            string execId, string tipo, TimeSpan duracao, IReadOnlyList<ExecucaoItem> execucoes, IEnumerable<TestResult> estadoFinal)
        {
            var sb = new StringBuilder();
            AppendCabecalhoRelatorio(sb, sel, folder, execId, tipo, duracao);
            sb.AppendLine("Testes executados nesta sessão:");
            if (execucoes.Count == 0)
                sb.AppendLine("(nenhum teste concluído)");
            foreach (var e in execucoes)
            {
                string det = string.IsNullOrWhiteSpace(e.Detalhe) ? string.Empty : " — " + e.Detalhe;
                sb.AppendLine($"[{e.Status}] {e.Numero:00}. {e.Nome} ({e.DuracaoMs:0} ms){det}");
            }
            sb.AppendLine(new string('-', 72));
            sb.AppendLine("Matriz atual de testes:");
            int n = 1;
            foreach (var r in estadoFinal)
            {
                string det = string.IsNullOrWhiteSpace(r.Detalhe) ? string.Empty : " — " + r.Detalhe;
                sb.AppendLine($"[{r.Status}] {n:00}. {r.Nome}{det}");
                n++;
            }
            return sb.ToString();
        }

        private static string MontarRelatorioIndividual(DeviceOption sel, DiagnosticoStorage.DeviceFolder folder,
            string execId, string tipo, ExecucaoItem item, string saida)
        {
            var sb = new StringBuilder();
            AppendCabecalhoRelatorio(sb, sel, folder, execId, tipo, TimeSpan.FromMilliseconds(item.DuracaoMs));
            string det = string.IsNullOrWhiteSpace(item.Detalhe) ? string.Empty : " — " + item.Detalhe;
            sb.AppendLine($"[{item.Status}] {item.Numero:00}. {item.Nome} ({item.DuracaoMs:0} ms){det}");
            sb.AppendLine(new string('-', 72));
            sb.AppendLine("Saída:");
            sb.AppendLine(string.IsNullOrWhiteSpace(saida) ? "(sem saída)" : Truncate(saida, 16000));
            return sb.ToString();
        }

        private void MarkRemainingPending(int start, string detail)
        {
            for (int j = start; j < TestCount && j < _results.Count; j++)
            {
                var r = _results[j];
                r.DetalheCurto = string.Empty;
                r.Detalhe = detail;
                r.Saida = string.Empty;
                r.Status = StPend;
                r.StatusGlyph = "◷";
                r.StatusFg = StPendFg;
                r.StatusBg = StPendBg;
                r.StatusBorder = StPendBorder;
            }
        }

        private void UpdateRunState(bool running)
        {
            BtnExecutar.IsEnabled = !running;
            BtnQuickAtualizar.IsEnabled = !running;
            BtnF1.IsEnabled = !running;
            UpdateRunButtonText();
        }

        private void UpdateRunButtonText()
        {
            if (_isRunning && _runStopwatch != null)
            {
                TimeSpan t = _runStopwatch.Elapsed;
                BtnExecutar.Content = $"Executando Diagnóstico... ({(int)t.TotalMinutes:00}:{t.Seconds:00})";
            }
            else
            {
                BtnExecutar.Content = _lastRunDuration.HasValue
                    ? $"Executar Diagnóstico Completo ({_lastRunDuration.Value:mm\\:ss})"
                    : "Executar Diagnóstico Completo";
            }
        }

        private void BtnStop_Click(object sender, RoutedEventArgs e) => PararTestes();

        public void PararTestes()
        {
            if (!_isRunning) return;
            try { _cts?.Cancel(); }
            catch { }
            AppendConsole("[PENDENTE] Parada solicitada pelo usuário.", AmberBrush);
        }

        private void ResetResults(string detail)
        {
            while (_results.Count > TestCount) _results.RemoveAt(_results.Count - 1);
            for (int i = 0; i < TestCount; i++)
            {
                TestResult r;
                if (i < _results.Count) r = _results[i];
                else
                {
                    r = new TestResult();
                    _results.Add(r);
                }
                r.Nome = TestNames[i];
                r.DetalheCurto = string.Empty;
                r.Detalhe = detail;
                r.Saida = string.Empty;
                r.Status = StPend;
                r.StatusGlyph = "◷";
                r.StatusFg = StPendFg;
                r.StatusBg = StPendBg;
                r.StatusBorder = StPendBorder;
            }
        }

        private static void CopyResult(TestResult dst, TestResult src)
        {
            dst.Nome = src.Nome;
            dst.DetalheCurto = src.DetalheCurto;
            dst.Detalhe = src.Detalhe;
            dst.Saida = src.Saida;
            dst.Status = src.Status;
            dst.StatusGlyph = src.StatusGlyph;
            dst.StatusFg = src.StatusFg;
            dst.StatusBg = src.StatusBg;
            dst.StatusBorder = src.StatusBorder;
        }

        public void RunShortcut(int code)
        {
            switch (code)
            {
                case 1: _ = ExecutarTodosAsync(); break;
                case 2: RunTestIndex(3); _ = AtualizarPerformanceAsync(); break;
                case 3: RunTestIndex(1); break;
                case 4: RunTestIndex(5); break;
                case 5: RunTestIndex(2); _ = CarregarDadosDispositivoAsync(); break;
                case 6: RunTestIndex(7); RunTestIndex(6); break;
                case 8: RunTestIndex(4); break;
            }
        }

        private void RunTestIndex(int index)
        {
            var sel = _selected;
            if (sel == null)
            {
                AppendConsole("Selecione um equipamento para executar o teste.", AmberBrush);
                return;
            }
            if (_isRunning) return;
            string serial = sel.Serial;
            string usb = sel.USBPort ?? string.Empty;
            string execId = "IND-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + "-" + (index + 1).ToString("00", Inv);
            var folder = ObterOuCriarPastaAparelho(sel);
            _ = Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                TestResult r;
                try { r = ExecuteTest(index, serial, usb); }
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
                DiagnosticoStorage.RegistrarTeste(folder, execId, "INDIVIDUAL",
                    r.Nome, r.Status, r.Detalhe, item.DuracaoMs);
                DiagnosticoStorage.SalvarSessao(folder, execId, "teste_" + (index + 1).ToString("00", Inv),
                    MontarRelatorioIndividual(sel, folder, execId, "TESTE INDIVIDUAL — " + r.Nome, item, r.Saida));
                Dispatcher.Invoke(() =>
                {
                    var existing = _results.FirstOrDefault(x => x.Nome == TestNames[index]);
                    if (existing != null) CopyResult(existing, r);
                    else _results.Add(r);
                    AppendConsole($"[{r.Status}] {r.DisplayText}", r.StatusFg);
                    AppendConsoleBlock(r.Saida);
                    if (_selected != null && _selected.Serial == serial)
                    {
                        _deviceFolder = folder;
                        _deviceFolderSerial = serial;
                        DiagnosticoStorage.SalvarEstadoAtual(folder, ColetarEstadoAtual());
                        AppendConsole("Registro do aparelho atualizado em: " + folder.Pasta, MutedBrush);
                    }
                });
            });
        }

        private void BtnF1_Click(object sender, RoutedEventArgs e) => RunShortcut(1);
        private void BtnF2_Click(object sender, RoutedEventArgs e) => RunShortcut(2);
        private void BtnF3_Click(object sender, RoutedEventArgs e) => RunShortcut(3);
        private void BtnF4_Click(object sender, RoutedEventArgs e) => RunShortcut(4);
        private void BtnF5_Click(object sender, RoutedEventArgs e) => RunShortcut(5);
        private void BtnF6_Click(object sender, RoutedEventArgs e) => RunShortcut(6);
        private void BtnF8_Click(object sender, RoutedEventArgs e) => RunShortcut(8);

        private void ListResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isRunning) return;
            if (ListResults.SelectedItem is TestResult r && !string.IsNullOrWhiteSpace(r.Saida))
            {
                ClearConsole();
                AppendConsole($"=== {r.DisplayText} [{r.Status}] ===", ConsoleCyanBrush);
                AppendConsoleBlock(r.Saida);
            }
        }

        private TestResult ExecuteTest(int index, string serial, string usbPort)
        {
            switch (index)
            {
                case 0:
                {
                    string output = RunShell(serial, "echo TACE_DIAG_OK", 512);
                    bool ok = output.Contains("TACE_DIAG_OK", StringComparison.Ordinal);
                    string shortD = usbPort.Length > 0 ? $"USB {usbPort}" : "ADB";
                    return MakeResult(index, ok ? StPass : StFalha, shortD,
                        ok ? "Shell ADB respondeu corretamente." : "Shell ADB não respondeu.", output);
                }
                case 1:
                {
                    string output = RunShell(serial, "wm size; wm density; getevent -lp 2>&1 | head -n 40", 8192);
                    string size = ExtractLine(output, "Physical size:");
                    string density = ExtractLine(output, "Physical density:");
                    bool hasRes = size.Contains('x');
                    bool touch = output.Contains("ABS_MT", StringComparison.Ordinal)
                                 || output.Contains("BTN_TOUCH", StringComparison.Ordinal)
                                 || output.Contains("touch", StringComparison.OrdinalIgnoreCase);
                    string shortD = hasRes ? $"{size} • {(touch ? "touch OK" : "sem touch")}" : "Resolução não lida";
                    string st = hasRes && touch ? StPass : (hasRes ? StPend : StFalha);
                    string detail = hasRes
                        ? $"Resolução {size}" + (density.Length > 0 ? $", densidade {density}" : "") + (touch ? ", touchscreen detectado." : ", touchscreen não detectado via getevent.")
                        : "Não foi possível ler resolução/densidade.";
                    return MakeResult(index, st, shortD, detail, Truncate(output, 3000));
                }
                case 2:
                {
                    string output = RunShell(serial, "dumpsys battery", 4096);
                    int level = ParseInt(ExtractValue(output, "level:"));
                    string health = ExtractValue(output, "health:");
                    string status = ExtractValue(output, "status:");
                    string temp = ExtractValue(output, "temperature:");
                    string voltage = ExtractValue(output, "voltage:");
                    bool badHealth = health is "3" or "4" or "5" or "6";
                    string healthText = MapBatteryHealth(health);
                    string st = level <= 0 ? StFalha : (badHealth ? StPend : StPass);
                    string shortD = $"Saúde: {healthText}";
                    string detail = $"Nível {level}% | Saúde: {healthText} | status={status}";
                    if (temp.Length > 0 && temp.All(char.IsDigit))
                        detail += $" | temp={int.Parse(temp, Inv) / 10.0:0.0}°C";
                    if (long.TryParse(voltage, NumberStyles.Integer, Inv, out long mv))
                        detail += $" | {mv}mV";
                    if (badHealth) detail += " — saúde da bateria degradada.";
                    return MakeResult(index, st, shortD, detail, output);
                }
                case 3:
                {
                    string coresRaw = RunShell(serial, "grep -c ^processor /proc/cpuinfo", 128).Trim();
                    int cores = ParseInt(coresRaw);
                    if (cores <= 0)
                        cores = CountCpuProcessors(RunShell(serial, "cat /proc/cpuinfo", 8192));
                    string freqOut = RunShell(serial,
                        "cat /sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq 2>/dev/null; echo @@; cat /sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq 2>/dev/null", 512);
                    var fp = freqOut.Split(new[] { "@@" }, StringSplitOptions.None);
                    double curGhz = ParseKhzToGhz(fp.Length > 0 ? fp[0].Trim() : string.Empty);
                    double maxGhz = ParseKhzToGhz(fp.Length > 1 ? fp[1].Trim() : string.Empty);
                    string detail = $"Núcleos: {cores} | Frequência atual: {(curGhz > 0 ? curGhz.ToString("0.00", Inv) + " GHz" : "—")} | Máxima: {(maxGhz > 0 ? maxGhz.ToString("0.00", Inv) + " GHz" : "—")}.";
                    return MakeResult(index, cores > 0 ? StPass : StPend, string.Empty, detail, freqOut);
                }
                case 4:
                {
                    string cmd = "dd if=/dev/zero of=/data/local/tmp/tace_diag.bin bs=1048576 count=8 2>&1; " +
                                 "dd if=/data/local/tmp/tace_diag.bin of=/dev/null bs=1048576 2>&1; " +
                                 "rm -f /data/local/tmp/tace_diag.bin";
                    string output = RunShell(serial, cmd, 4096);
                    var rates = ParseDdRatesMb(output);
                    if (rates.Count > 0)
                    {
                        string rateText = FormatRate(rates.Max());
                        string detail = "Taxas medidas (MB/s): " + string.Join(", ", rates.Select(r => r.ToString("0.0", Inv))) + " — arquivo temporário removido.";
                        return MakeResult(index, StPass, rateText, detail, output);
                    }
                    return MakeResult(index, StPend, "Sem medição",
                        "Não foi possível medir leitura/escrita (dd sem taxa ou permissão negada).", Truncate(output, 2000));
                }
                case 5:
                {
                    string output = RunShell(serial, "dumpsys sensorservice 2>&1 | head -n 160", 8192);
                    int sensors = 0;
                    foreach (var rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (rawLine.TrimStart().StartsWith("0x", StringComparison.OrdinalIgnoreCase)) sensors++;
                    }
                    string shortD = sensors > 0 ? $"{sensors} ativos" : "Sem dados";
                    string detail = sensors > 0
                        ? $"{sensors} sensor(es) detectado(s) pelo sensorservice."
                        : "Não foi possível contar os sensores via dumpsys sensorservice.";
                    return MakeResult(index, sensors > 0 ? StPass : StPend, shortD, detail, Truncate(output, 2000));
                }
                case 6:
                {
                    string output = RunShell(serial, "dumpsys audio 2>&1 | head -n 60", 4096);
                    bool noService = string.IsNullOrWhiteSpace(output) || output.Contains("Can't find service", StringComparison.OrdinalIgnoreCase);
                    bool ok = !noService && output.Length > 20;
                    string st = ok ? StPass : (noService ? StFalha : StPend);
                    string detail = ok ? "Serviço de áudio respondeu via dumpsys." : (noService ? "Serviço de áudio não respondeu." : "Resposta insuficiente do serviço de áudio.");
                    return MakeResult(index, st, string.Empty, detail, Truncate(output, 2000));
                }
                case 7:
                {
                    string output = RunShell(serial, "dumpsys media.camera 2>&1 | head -n 50", 4096);
                    bool noService = string.IsNullOrWhiteSpace(output) || output.Contains("Can't find service", StringComparison.OrdinalIgnoreCase);
                    if (noService)
                        return MakeResult(index, StFalha, string.Empty, "Serviço de câmera não respondeu.", Truncate(output, 1500));
                    int cams = 0;
                    var m = Regex.Match(output, @"Number of camera devices:\s*(\d+)", RegexOptions.IgnoreCase);
                    if (m.Success) int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out cams);
                    string detail = cams > 0
                        ? $"{cams} câmera(s) detectada(s). Foco e flash exigem validação manual no aparelho."
                        : "Serviço de câmera presente; foco e flash exigem validação manual no aparelho.";
                    return MakeResult(index, StPend, string.Empty, detail, Truncate(output, 2000));
                }
                case 8:
                {
                    string output = RunShell(serial, "settings get secure location_mode; settings get secure location_providers_allowed; cmd location is-location-enabled 2>/dev/null", 1024);
                    if (string.IsNullOrWhiteSpace(output))
                        return MakeResult(index, StNaoFeito, string.Empty, "Não foi possível consultar a localização.", output);
                    string lower = output.ToLowerInvariant();
                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    string mode = lines.Length > 0 ? lines[0].Trim() : string.Empty;
                    bool enabled = lower.Contains("true") || mode == "3" || lower.Contains("gps") || lower.Contains("network");
                    if (!enabled || mode == "0")
                        return MakeResult(index, StNaoFeito, string.Empty, $"Localização desativada no aparelho (location_mode='{mode}').", output);
                    return MakeResult(index, StPend, string.Empty, "Localização habilitada; obtenção de fix de GPS exige teste em campo/manual.", Truncate(output, 1000));
                }
                case 9:
                {
                    string output = RunShell(serial, "settings get global bluetooth_on; settings get global wifi_on; dumpsys wifi 2>&1 | head -n 6", 2048);
                    if (string.IsNullOrWhiteSpace(output))
                        return MakeResult(index, StNaoFeito, string.Empty, "Não foi possível consultar Bluetooth/Wi-Fi.", output);
                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    string bt = lines.Length > 0 ? lines[0].Trim() : "?";
                    string wifi = lines.Length > 1 ? lines[1].Trim() : "?";
                    string detail = $"Bluetooth: {(bt == "1" ? "ligado" : "desligado")} | Wi-Fi: {(wifi == "1" ? "ligado" : "desligado")}. Medição de latência não é exposta via ADB sem tráfego de teste.";
                    return MakeResult(index, StPend, string.Empty, detail, Truncate(output, 1500));
                }
                case 10:
                {
                    string output = RunShell(serial, "dumpsys vibrator 2>&1 | head -n 20", 2048);
                    bool noService = string.IsNullOrWhiteSpace(output)
                                     || output.Contains("Can't find service", StringComparison.OrdinalIgnoreCase)
                                     || output.Contains("not found", StringComparison.OrdinalIgnoreCase);
                    if (noService)
                        return MakeResult(index, StFalha, "Serviço ausente", "Serviço de vibração não respondeu via dumpsys vibrator.", Truncate(output, 1500));
                    return MakeResult(index, StPend, "Serviço presente",
                        "Serviço de vibração respondeu; validação do motor háptico exige acionamento manual no aparelho.", Truncate(output, 1500));
                }
                default:
                {
                    string output = RunShell(serial, "dumpsys usb 2>&1 | head -n 30", 2048);
                    bool ok = !string.IsNullOrWhiteSpace(output) && !output.Contains("Can't find service", StringComparison.OrdinalIgnoreCase);
                    if (!ok)
                        return MakeResult(index, StErro, "Sem leitura", "dumpsys usb não retornou dados.", Truncate(output, 1000));
                    return MakeResult(index, StPend, "Leitura USB OK",
                        "dumpsys usb respondeu; negociação Power Delivery não é exposta de forma padronizada via ADB.", Truncate(output, 1500));
                }
            }
        }

        private static TestResult MakeResult(int index, string status, string detailShort, string detail, string output)
        {
            var style = StatusStyle(status);
            return new TestResult
            {
                Nome = TestNames[index],
                DetalheCurto = detailShort,
                Detalhe = detail,
                Saida = output,
                Status = status,
                StatusGlyph = style.Glyph,
                StatusFg = style.Fg,
                StatusBg = style.Bg,
                StatusBorder = style.Border
            };
        }

        private static TestResult MakeErroResult(int index, Exception ex)
            => MakeResult(index, StErro, "Exceção", ex.Message, ex.ToString());

        private static (Brush Fg, Brush Bg, Brush Border, string Glyph) StatusStyle(string status) => status switch
        {
            StPass => (StPassFg, StPassBg, StPassFg, "✓"),
            StFalha => (StFailFg, StFailBg, StFailFg, "✕"),
            StErro => (StErrFg, StErrBg, StErrFg, "⚠"),
            StNaoFeito => (StPendFg, StPendBg, StPendBorder, "○"),
            _ => (StPendFg, StPendBg, StPendBorder, "◷")
        };

        private static double ParseKhzToGhz(string value)
        {
            if (!long.TryParse(value, NumberStyles.Integer, Inv, out long khz) || khz <= 0) return 0;
            return khz / 1000000.0;
        }

        private static List<double> ParseDdRatesMb(string output)
        {
            var list = new List<double>();
            var matches = Regex.Matches(output, @"(\d+(?:[.,]\d+)?)\s*([KMG]?B?/s)", RegexOptions.IgnoreCase);
            foreach (Match m in matches)
            {
                string num = m.Groups[1].Value.Replace(',', '.');
                if (!double.TryParse(num, NumberStyles.Float, Inv, out double v)) continue;
                string unit = m.Groups[2].Value.ToUpperInvariant();
                if (unit.StartsWith("K", StringComparison.Ordinal)) v /= 1024.0;
                else if (unit.StartsWith("G", StringComparison.Ordinal)) v *= 1024.0;
                else if (unit.StartsWith("B", StringComparison.Ordinal)) v /= 1024.0 * 1024.0;
                list.Add(v);
            }
            return list;
        }

        private static string FormatRate(double mbPerSec)
        {
            if (mbPerSec >= 1024) return (mbPerSec / 1024.0).ToString("0.00", Inv) + " GB/s";
            return mbPerSec.ToString("0.0", Inv) + " MB/s";
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLen) return text ?? string.Empty;
            return text.Substring(0, maxLen) + "\n... (saída truncada)";
        }
        // ------------------------------------------------------------------
        // Console ADB / Logcat
        // ------------------------------------------------------------------

        private static string NormalizeDeviceCommand(string raw)
        {
            string cmd = (raw ?? string.Empty).Trim();
            if (cmd.Length == 0) return cmd;
            if (!cmd.StartsWith("adb", StringComparison.OrdinalIgnoreCase)) return cmd;
            string rest = cmd.Substring(3).TrimStart();
            if (rest.StartsWith("-s ", StringComparison.OrdinalIgnoreCase))
            {
                int sp = rest.IndexOf(' ', 3);
                if (sp < 0) return string.Empty;
                rest = rest.Substring(sp + 1).TrimStart();
            }
            if (rest.StartsWith("shell", StringComparison.OrdinalIgnoreCase))
                rest = rest.Substring(5).TrimStart();
            return rest;
        }

        private async Task RunConsoleCommandAsync(string rawCmd)
        {
            string display = (rawCmd ?? string.Empty).Trim();
            if (display.Length == 0) return;
            string deviceCmd = NormalizeDeviceCommand(display);
            if (deviceCmd.Length == 0) return;

            var sel = _selected;
            if (sel == null)
            {
                AppendConsole("Selecione um equipamento primeiro.", AmberBrush);
                return;
            }
            string serial = sel.Serial;
            AppendConsole($"$ {display}", ConsoleCyanBrush);
            string output = await Task.Run(() => RunShell(serial, deviceCmd, 32768));
            if (_selected == null || _selected.Serial != serial) return;
            AppendConsoleBlock(output);
        }

        private void ClearConsole()
        {
            _consoleBuffer.Clear();
        }

        private void AppendConsole(string text, Brush? color = null)
        {
            if (text == null) return;
            _consoleBuffer.AppendLine(text);
        }

        private void AppendConsoleBlock(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                AppendConsole("(sem saída)", MutedBrush);
                return;
            }
            foreach (var rawLine in text.Replace("\r", string.Empty).Split('\n'))
            {
                string line = rawLine.TrimEnd();
                Brush color = ConsoleTextBrush;
                if (line.Contains(" E/", StringComparison.Ordinal)
                    || line.Contains(" F/", StringComparison.Ordinal)
                    || line.Contains(" E ", StringComparison.Ordinal)
                    || line.Contains(" F ", StringComparison.Ordinal)
                    || line.Contains("FATAL", StringComparison.Ordinal)
                    || line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("Exception", StringComparison.OrdinalIgnoreCase))
                {
                    color = RedBrush;
                }
                else if (line.Contains(" W/", StringComparison.Ordinal) || line.Contains(" W ", StringComparison.Ordinal))
                {
                    color = AmberBrush;
                }
                else if (line.Contains(" I/", StringComparison.Ordinal) || line.Contains(" I ", StringComparison.Ordinal))
                {
                    color = BrushFromHex("#7DD3FC");
                }
                else if (line.Contains(" D/", StringComparison.Ordinal) || line.Contains(" D ", StringComparison.Ordinal))
                {
                    color = ConsoleCyanBrush;
                }
                else if (line.Contains(" V/", StringComparison.Ordinal) || line.Contains(" V ", StringComparison.Ordinal))
                {
                    color = MutedBrush;
                }
                else if (line.Length > 0 && line[0] == '[')
                {
                    color = ConsoleCyanBrush;
                }
                AppendConsole(line, color);
            }
        }


        private void BtnExportar_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = _selected != null ? ObterOuCriarPastaAparelho(_selected) : _deviceFolder;
                string file = DiagnosticoStorage.SalvarConsole(folder, _consoleBuffer.ToString());
                if (string.IsNullOrWhiteSpace(file))
                    throw new InvalidOperationException("Não foi possível gravar o arquivo do console.");
                string detalhePasta = folder != null && !string.IsNullOrWhiteSpace(folder.Pasta)
                    ? $"\n\nPasta do aparelho:\n{folder.Pasta}"
                    : string.Empty;
                MessageBox.Show($"Log exportado:\n{file}{detalhePasta}", "Exportar", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Falha ao exportar: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnAbrirPasta_Click(object sender, RoutedEventArgs e)
        {
            var folder = _selected != null ? ObterOuCriarPastaAparelho(_selected) : _deviceFolder;
            DiagnosticoStorage.AbrirPasta(folder);
        }

        private void BtnHistorico_Click(object sender, RoutedEventArgs e)
        {
            var folder = _selected != null ? ObterOuCriarPastaAparelho(_selected) : _deviceFolder;
            if (folder == null)
            {
                MessageBox.Show("Selecione um equipamento para consultar o histórico.", "Histórico",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var linhas = DiagnosticoStorage.LerHistoricoRecente(folder, 40);
            if (linhas.Count == 0)
            {
                MessageBox.Show("Nenhum teste registrado ainda para este aparelho.\n\nPasta: " + folder.Pasta,
                    "Histórico", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string texto = $"Aparelho: {folder.Nome} | SN {folder.Serial} | MAC {folder.MAC}\nPasta: {folder.Pasta}\n\n"
                + string.Join(Environment.NewLine, linhas);
            MessageBox.Show(texto, "Histórico de testes registrados", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // Acoes rapidas da barra de dispositivo
        // ------------------------------------------------------------------
        private async void BtnQuickAtualizar_Click(object sender, RoutedEventArgs e) => await AtualizarDispositivosAsync();

        private void BtnQuickWifi_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Conexão ADB via Wi-Fi ainda não implementada nesta versão.", "Em desenvolvimento",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnQuickReboot_Click(object sender, RoutedEventArgs e)
        {
            var sel = _selected;
            if (sel == null) { MessageBox.Show("Selecione um equipamento.", "Aviso"); return; }
            if (_cfgConfirmReboot &&
                MessageBox.Show($"Reiniciar {sel.Modelo} ({sel.Serial})?", "Reiniciar", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _ = RunConsoleCommandAsync("reboot");
        }

        private void BtnQuickPrint_Click(object sender, RoutedEventArgs e)
        {
            var sel = _selected;
            if (sel == null) { MessageBox.Show("Selecione um equipamento.", "Aviso"); return; }
            _ = RunConsoleCommandAsync("screencap -p /sdcard/TACE_print.png");
            AppendConsole("(dica: imagem salva em /sdcard/TACE_print.png no aparelho)", MutedBrush);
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
            if (sender is not Button btn) return;
            _ = AbrirPaginaSidebarAsync(btn);
        }

        private void UpdateSidebarHighlight(Button active)
        {
            if (SidebarPanel == null) return;
            foreach (var child in SidebarPanel.Children.OfType<Button>())
            {
                if (child == active)
                {
                    child.Background = new LinearGradientBrush(
                        (Color)ColorConverter.ConvertFromString("#2D1F5E"),
                        (Color)ColorConverter.ConvertFromString("#1B143B"),
                        new Point(0, 0), new Point(1, 0));
                    child.Foreground = Brushes.White;
                    child.BorderBrush = BrushFromHex("#7C3AED");
                    child.BorderThickness = new Thickness(1);
                    child.Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = (Color)ColorConverter.ConvertFromString("#7C3AED"),
                        BlurRadius = 18,
                        ShadowDepth = 0,
                        Opacity = 0.5
                    };
                }
                else
                {
                    child.ClearValue(Control.BackgroundProperty);
                    child.ClearValue(Control.ForegroundProperty);
                    child.ClearValue(Control.BorderBrushProperty);
                    child.ClearValue(Control.BorderThicknessProperty);
                    child.Effect = null;
                }
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static string RunShell(string serial, string command, int maxLen = 8192)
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

        private static string GetProp(string serial, string key) => RunShell(serial, "getprop " + key, 256).Trim();

        private static string ExtractLine(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int idx = line.IndexOf(label, StringComparison.Ordinal);
                if (idx >= 0) return line.Substring(idx + label.Length).Trim();
            }
            return string.Empty;
        }

        private static string ExtractValue(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (t.StartsWith(label, StringComparison.Ordinal))
                    return t.Substring(label.Length).Trim();
            }
            return string.Empty;
        }

        private static int ParseInt(string s) => int.TryParse(s, NumberStyles.Integer, Inv, out int v) ? v : 0;

        private static long ParseMeminfo(string text, string label)
        {
            foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (!t.StartsWith(label, StringComparison.Ordinal)) continue;
                var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, Inv, out long v)) return v;
            }
            return 0;
        }

        private static Brush BrushFromHex(string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>
        /// Returns the value if not null/empty, otherwise returns "—".
        /// Used as a helper across partial class members.
        /// </summary>
        private static string ValorOuTraco(string texto)
        {
            if (string.IsNullOrEmpty(texto))
                return "—";
            return texto;
        }

        /// <summary>
        /// Parses the IP address from the output of 'ip addr show wlan0'.
        /// </summary>
        private static string ParseWifiIp(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return "—";
            // Procura por inet seguido de endereço (ex: inet 192.168.1.5/24 brd 192.168.1.255 scope global wlan0)
            var match = Regex.Match(output, @"inet\s+([\d.]+)/", RegexOptions.IgnoreCase);
            if (match.Success)
                return match.Groups[1].Value;
            // Fallback: tenta pegar o primeiro padrão de IP da saída
            var ipMatch = Regex.Match(output, @"[\d]+\.[\d]+\.[\d]+\.[\d]+");
            if (ipMatch.Success)
                return ipMatch.Value;
            return "—";
        }




    }
}
