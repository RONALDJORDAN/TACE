# Módulo Diagnóstico — TACE

Registro de criação e de todas as alterações do módulo **Diagnóstico** (painel completo de inspeção do equipamento via ADB) e dos ajustes relacionados no projeto TACE.

- **Projeto:** TACE — Tablet Auditor & Configurator for Education (motor C `BotEngine.dll` + UI WPF `TACEui.exe`)
- **Autor da implementação:** Jordan Araujo
- **Última versão compilada:** `19.12.2026.1044` (TESTE — console ADB/Logcat removido do Dashboard)
- **Local dos binários:** `data/output/` (TESTE) e `TACE_Release/` (portátil)

---

## 1. Visão geral

O Diagnóstico é um módulo do menu superior (ao lado de Monitor ADB, BotLearn, Gestão, Configurações e Sobre). Exibe um painel único de tela com:

- Seletor de equipamento conectado por ADB (somente aparelhos autorizados).
- Informações reais do dispositivo.
- Monitores de desempenho em tempo real (CPU, RAM, GPU, temperatura/throttling).
- Matriz de 12 testes automatizados (somente leitura, sem alterar o aparelho).
- Console ADB/Logcat **removido do Dashboard** (rodapé mantém apenas Status da Bateria + atalhos); o console permanece disponível nas subpáginas **Terminal & Shell ADB** e **Analisador de Logcat**.
- Registros persistentes por aparelho: pasta nomeada com nome + número de série + MAC, histórico CSV de todos os testes, relatórios de sessão, estado atual, perfil e console.
- Subpáginas funcionais para os 12 itens do menu lateral: Dashboard, Informações do Dispositivo, Diagnóstico de Bateria, Monitor de CPU & Memória, Armazenamento & Arquivos, Testes de Tela & Sensores, Gerenciador de Apps, Terminal & Shell ADB, Analisador de Logcat, Relatórios de Diagnóstico, Ferramentas & Utilitários e Configurações.
- Resumo de bateria e atalhos de função `[F1]`–`[F8]` + Parar `[ESC/ESP]`.
- Ações rápidas: Atualizar, Reiniciar, Print (screencap); Wi-Fi e Espelhamento em desenvolvimento.

Todas as operações são **somente leitura** (exceto os botões explícitos de Reiniciar/Print, que agem no aparelho após confirmação/intenção de captura).

---

## 2. Arquivos

| Arquivo | Função |
|---|---|
| `src/ui/Views/DiagnosticoView.xaml` | Layout (GUI) do módulo |
| `src/ui/Views/DiagnosticoView.xaml.cs` | Lógica: P/Invoke do motor, testes, monitores, console, atalhos, integração com registros |
| `src/ui/Views/DiagnosticoView.Subpages.cs` | Lógica das subpáginas do menu lateral (11 páginas funcionais + navegação/host), preferências e exportações |
| `src/ui/Core/DiagnosticoStorage.cs` | Persistência por aparelho: pasta nomeada com nome + SN + MAC, perfil, histórico CSV, sessões, estado atual, console e leitura do histórico |
| `src/ui/Views/MainWindow.xaml` | Botão de menu `Diagnóstico` entre BotLearn e Gestão |
| `src/ui/Views/MainWindow.xaml.cs` | Campo `_diagnosticoView`, navegação `NavigateToDiagnostico()`, destaque no menu, roteamento de atalhos de teclado |
| `memoria de desenvolvimento/memoria_bot_rpa.md` | Histórico cronológico (entradas 2026-12-15 a 2026-12-18) |
| `docs/registros/2026-12-18/` | Logs de build/auditoria das versões |

---

## 3. Paleta de cores (identidade TACE)

| Uso | Cor |
|---|---|
| Canvas / fundo | `#0C0C14` (roxo-grafite azul-ardósia) |
| Cards | `#14141F` / `#101018` |
| Bordas | `#2A2A40` |
| Acento marca (roxo/lilás) | `#7C3AED` / `#A78BFA` |
| CPU / telemetria ciano | `#22D3EE` |
| RAM / azul-royal | `#3B82F6` |
| GPU / lilás | `#A78BFA` |
| PASSOU | `#22C55E` (verde) |
| PENDENTE | `#F59E0B` (âmbar) |
| FALHA | `#EF4446` (vermelho) |
| ERRO | `#F87171` (coral) |

---

## 4. Estrutura de layout (tela única)

Grid raiz `Auto / Auto / * / Auto`:

1. **Cabeçalho do módulo** — título, badge de dispositivos, ComboBox de equipamentos e botão Atualizar.
2. **Faixa de dispositivo + ações rápidas** — LED verde + `modelo • serial • USB • ADB AUTORIZADO`; botões Atualizar / Wi-Fi / Reiniciar / Print / Espelhamento.
3. **Área principal (3 colunas + menu lateral, 230px):**
   - **Menu lateral (12 itens)** — Terminal/Logcat trocam a aba do console; Bateria/CPU-Tela/Storage disparam testes.
   - **Informações do Dispositivo** — ilustração de tablet + 12 campos (modelo, marca, série, MAC, Android, CPU/cores, RAM, armazenamento, root, SELinux, conexão ADB).
   - **Monitores de Desempenho** — gauges circulares CPU/RAM/GPU com min/max e barra; bloco de throttling/temperatura com badge NORMAL/ALTO/CRÍTICO e gráfico de linha (histórico de 60 amostras).
   - **Matriz de Testes** — resumo PASSOU/FALHAS/PENDENTES + Executar Completo/Parar + lista com selos coloridos.
4. **Rodapé (2 colunas):**
   - **Console ADB/Logcat** — abas Logcat/Terminal/Dumpsys Battery/Processos, saída, campo de comando + Enviar/Limpar/Exportar.
   - **Resumo da Bateria + atalhos `[F1]–[F8]` + Parar [ESC/ESP]**.

As linhas `*` fazem a lista/throttling se esticarem e rolam internamente; cabeçalho/faixa/rodapé permanecem visíveis (layout de tela única).

---

## 5. Testes (13, todos leitura)

1. Shell ADB (baseline `echo TACE_DIAG_OK`)
2. Boot completo (`sys.boot_completed`)
3. Versão do Android (`ro.build.version.release/sdk/date`)
4. Modelo/produto/fingerprint (`ro.product.*`, `ro.build.fingerprint`)
5. Resolução/densidade (`wm size`, `wm density`)
6. Bateria (`dumpsys battery`: nível, health, status, temp/voltaje)
7. Armazenamento `/data` (`df /data` → % uso; PASSOU/PENDENTE/FALHA)
8. Memória RAM (`/proc/meminfo` MemTotal/MemAvailable)
9. CPU/ABI/kernel (`ro.product.cpu.abi`, `ro.kernel.version`)
10. Root (`su -c id` → informativo, PASSOU)
11. Wakefulness (`dumpsys power` mWakefulness)
12. Modo avião (`settings get global airplane_mode_on`)
13. Data/hora (`date`)

Estados: PASSOU / PENDENTE / FALHA / ERRO. Antes da execução todos começam PENDENTE.

---

## 6. Mecanismo técnico

- **P/Invoke do motor** (`BotEngine.dll`, `CallingConvention.Cdecl`):
  - `Engine_RefreshDevices`, `Engine_GetDeviceCount`, `Engine_GetDevice(index, ref AdbDevice)`
  - `Engine_RunAdbShell(serial, command, StringBuilder, maxLen)`
- **Tempo real:** `DispatcherTimer` de 2s → CPU (`dumpsys cpuinfo`), RAM (`/proc/meminfo`), temperatura (`/sys/class/thermal/thermal_zone0/temp` ou `dumpsys thermalservice`).
- **Execução de testes:** em background (`Task.Run`) com atualização via `Dispatcher`; estado cancelável (`CancellationTokenSource`).
- **Console:** abas com comandos preset; Terminal aceita comando customizado; Exportar grava `logs/diagnostico_<yyyyMMdd_HHmmss>.txt`.
- **Atalhos:** botões `[F1]–[F8]` + `Parar`; também mapeados no teclado em `MainWindow.Window_PreviewKeyDown` quando o Diagnóstico está ativo.

---

## 7. Ações rápidas

- **Reiniciar:** confirmação → `adb shell reboot`.
- **Print:** `adb shell screencap -p /sdcard/TACE_print.png` (imagem no aparelho).
- **Wi-Fi / Espelhamento:** mensagem "em desenvolvimento" (não implementados nesta versão).

---

## 8. Histórico de alterações (tudo feito nesta sessão)

### 8.1 F1 Vision 7 — Debloat (`src/core/functions/vision7/f1_vision_tab7.c`)
- Adicionados 3 pacotes ao array `V7_DEBLOAT_PACKAGES`:
  - `com.google.android.play.games` (Play Games)
  - `com.google.android.apps.books` (Play Livros)
  - `com.google.android.apps.adm` (Encontrar Meu Dispositivo)
- Total: 50 pacotes (era 47). Método mantido: uninstall-first + disable + suspend batched.

### 8.2 BotLearnView — simplificação (`src/ui/Views/BotLearnView.xaml` / `.xaml.cs`)
- Removido dashboard KPI (5 cards) e "Diagnóstico do Seletor" (ComboBox simulador + painel).
- Mantido: Ranking Heurístico agrupado por etapa, filtros por modelo, busca, expanders, Backups, Reset.
- Removidos métodos `AtualizarKpis`, `ComboSimulador_SelectionChanged`, `AtualizarSimulador`, `LimparDiagnostico`.
- `Grid.RowDefinitions` 6 → 4. Corrigido bug de crash: `TxtRankingEmpty` movido para fora do `ListView` (estava adicionado à coleção `Items` e quebrava `ItemsSource`).

### 8.3 Módulo Diagnóstico — criação (`DiagnosticoView.xaml` / `.xaml.cs` + `MainWindow`)
- Adicionado botão de menu `Diagnóstico`, campo/navegação/destaque em `MainWindow`, e roteamento de F1–F8/ESC/Espa.
- 13 testes, monitores em tempo real, informações reais, console com abas/exportação, resumo de bateria, atalhos e ações rápidas.

### 8.4 Redesenho do layout (por especificação)
- Paleta roxo/lilás + semântica verde/âmbar/vermelho; faixa de dispositivo com ações rápidas; menu lateral de 12 itens; 3 colunas; rodapé com console + bateria/atalhos.

### 8.5 Ajuste para tela única
- Corrigido `RowDefinitions` de Monitores e Testes (estavam com 3 linhas, conteúdo na linha 3 → altura 0/clipping). Agora Auto/Auto/Auto/*.
- Compactação: console 140→110, ilustração 120×180→110×150, gauges 72→64, canvas de temperatura sem altura fixa.

### 8.6 Correções de compilação ao longo do processo
- Variável `out` (palavra-chave C#) renomeada para `output`.
- Evento `SelectedItemChanged` → `SelectionChanged` com guarda `_isRunning`.
- `DispatcherTimer.Dispatcher` é read-only (removida atribuição).
- Campos nulos inicializados com `null!`; `_selected = ... as DeviceOption ?? null!`.
- Removidas referências a `TxtResultCount`/`PlaceholderText` (não existem no XAML) e handlers `BtnF*` duplicados.
- Comentários XML sem `--` (inválido em comentário XML).
- `Canvas` sem `CornerRadius` (propriedade inexistente).

---

## 9. Builds e validação

| Build | Versão | Resultado |
|---|---|---|
| TESTE | `17.12.2026.1500` / `1501` | OK (módulo criado) |
| TESTE | `17.12.2026.1545` | OK (redesenho) |
| TESTE | `17.12.2026.1552` | OK (tela única, zero warnings) |
| TESTE | `17.12.2026.1623` / `1625` | OK (redesign fiel à imagem + 12 testes + correções; zero warnings) |
| TESTE | `18.12.2026.0946` | OK (polimento visual fiel à referência: paleta navy/glass, glow neon, tipografia e proporções) |
| TESTE | `18.12.2026.1004` / `1006` | OK (registros persistentes por aparelho: pasta SN+MAC, CSV histórico, sessões, estado atual, console, botões Pasta/Histórico; zero warnings) |
| TESTE | `18.12.2026.1018` | OK (módulo Diagnóstico aberto por padrão ao iniciar o TACE; zero warnings) |
| TESTE | `18.12.2026.1029` / `1031` | OK (subpáginas funcionais para os 12 itens do menu lateral; zero warnings) |
| TESTE | `18.12.2026.1046` | OK (menu superior reordenado com Diagnóstico como primeiro item; zero warnings) |
| TESTE | `18.12.2026.1050` | OK (card de Throttling/Temperatura responsivo; zero warnings) |
| TESTE | `19.12.2026.1044` | OK (console ADB/Logcat removido do Dashboard; rodapé somente Bateria + Atalhos; zero warnings/errors) |
| RELEASE | `17.12.2026.1501` / `1545` / `1554` | OK |
| Execução | — | App inicia sem crash (10–12s+), `anti_crash.log` só inicialização |

Auditorias: `docs/registros/2026-12-17/14-57` … `2026-12-19/10-44`.

---

## 10. Notas / pendências

- Requer aparelho autorizado por ADB para executar testes; sem tablet físico no ambiente de desenvolvimento, a validação foi compilação + inicialização.
- GPU e ciclos de bateria podem exibir "—" se o aparelho não expuser esses dados via ADB.
- Wi-Fi (pairing/trusted) e Espelhamento (scrcpy) ficaram como "em desenvolvimento".
- Alterações ainda **não commitadas** no git.

---

## 11. Como executar

1. Build: `scripts/scripts de controle/ControleGeral.bat 1` (TESTE) ou `2` (RELEASE).
2. Executar: `data\output\TACEui.exe` (TESTE) ou `TACE_Release\TACEui.exe` (RELEASE).
3. Navegar para **Diagnóstico** no menu superior.
4. Selecionar o aparelho, clicar **Executar Completo** (ou `[F1]`).
5. Atalhos: `[F2]` CPU/RAM, `[F3]` Tela/Touch, `[F4]` Sensores, `[F5]` Bateria, `[F6]` Câmera/Áudio, `[F8]` Armazenamento; `[ESC]/[Espaço]` parar.

---

## 12. Atualização 2026-12-17 (redesign fiel à imagem de referência + correções)

### 12.1 Layout (`DiagnosticoView.xaml`)
- Reescrito do zero seguindo a imagem de referência: sidebar "MENU PRINCIPAL" com 12 itens; barra superior de dispositivo conectado + ações rápidas (Atualizar Dispositivos, Conectar ADB Wi-Fi, Reiniciar Aparelho, Tirar Print, Espelhamento scrcpy); 3 colunas:
  - **Informações do Aparelho** — ilustração técnica + 11 campos (Nome do Dispositivo, Marca, Modelo, Número de Série, Endereço MAC (Wi-Fi), Versão do Android, Processador (CPU), Memória RAM, Armazenamento, Status Root, Conexão ADB).
  - **Monitores de Desempenho em Tempo Real** — 3 gauges circulares (CPU / RAM / GPU) com Mín/Máx, mini barras por núcleo, mini gráfico GPU; subcard "Throttling da CPU e Temperatura" com gráfico de linha, leitura `°C • NORMAL/ALTO/CRÍTICO`, limites e "CPU Throttling: ATIVO/INATIVO" + estabilidade.
  - **Matriz de Testes e Diagnósticos** — 12 testes com selos PASSOU/PENDENTE/NÃO FEITO/FALHA/ERRO e botão gradiente "Executar Diagnóstico Completo" (mostra tempo `mm:ss` durante execução).
- Rodapé 2 cards: **Console ADB & Logcat em Tempo Real** (4 abas: Logcat, Terminal ADB, Dumpsys Battery, Processos + input "adb shell dumpsys battery" + Enviar/Limpar/Exportar) e **Status da Bateria** (pílula `Nível | Saúde | Ciclos | Tensão`) + 8 atalhos coloridos 4x2 (`[F1]`…`[F8]` e Parar Testes `[ESC / ESPAÇO]`).
- Paleta: fundo `#080810`/`#0C0C16`, cards `#11111C`/`#0E0E18`, bordas `#24243A`/`#2A2A40`, roxo `#7C3AED`/`#A78BFA`, ciano/teal `#2DD4BF`/`#22D3EE`, azul `#38BDF8`, verde `#22C55E`/`#34D399`, âmbar `#F59E0B`, vermelho `#EF4444`/`#F87171`.

### 12.2 Lógica (`DiagnosticoView.xaml.cs`)
- **12 testes novos** (somente leitura): 1. Qualidade Conexão ADB; 2. Tela & Touchscreen; 3. Desgaste da Bateria; 4. Estresse de CPU & Frequência; 5. Velocidade Leitura/Escrita (dd); 6. Calibração de Sensores; 7. Áudio & Microfone Loopback; 8. Foco da Câmera & Flash; 9. Teste de GPS & Localização; 10. Latência Bluetooth & Wi-Fi; 11. Motor de Vibração / Háptico; 12. Porta USB Power Delivery.
- Leituras de informações e performance movidas para `Task.Run` (não bloqueiam a UI), com guarda de reentrada `_perfBusy`; snapshot único de performance com marcadores (`@@CPU`, `@@STAT`, `@@MEM`, `@@TEMP`, `@@TH`, `@@GPU`).
- Gauges circulares via `StrokeDashArray` em `Ellipse` (rotacionada -90°); gráficos de linha/área desenhados em `Canvas` (grade + polígono + polilinha).
- Console com `RichTextBox` colorido por severidade (Logcat), buffer `_consoleBuffer` para exportação em `logs/diagnostico_<ts>.txt`.
- Menu lateral funcional (atalhos para aba do console, testes, relatório/exportar, comandos ADB).

### 12.3 Correções de bugs
- **Comandos ADB:** `NormalizeDeviceCommand` remove prefixo `adb [-s serial] shell` antes de chamar `Engine_RunAdbShell` (o motor já monta `-s SERIAL shell ...`), corrigindo Logcat, Dumpsys, Processos, Reboot e Print.
- **Lista de informações:** uso de `ObservableCollection` (`_info.Clear()`) em vez de `ListInfo.Items.Clear()` (evitava `InvalidOperationException`).
- **Resolução/densidade:** teste 2 não exige mais `"dpi"` na saída de `wm density`.
- **CPU total:** parse da linha `TOTAL:` do `dumpsys cpuinfo` (antes pegava a 1ª linha com `%`, de um processo); todos os parses numéricos com `CultureInfo.InvariantCulture`.
- **Teclado:** `MainWindow` não intercepta mais a barra de Espaço quando o foco está em um `TextBox` (permite digitar comandos no console).
- **Motor C (`src/api.c`):** `Engine_RunAdbShell` agora valida ponteiros, usa buffer `args[2048]` e garante terminação `'\0'` com `snprintf`/`out_log[max_len-1]`.
- **SELinux/kernel:** não usados mais `ro.selinux`/`ro.kernel.version` (não padrão).

### 12.4 Build
- Build TESTE `ControleGeral.bat 1` → versão `17.12.2026.1623` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-17/16-23_Plataforma_TACE_DESKTOP_BUILD`. App inicia sem crash (10s+, `anti_crash.log`).
- Pendência: validação em tablet físico autorizado (sem aparelho conectado no ambiente).

---

## 13. Atualização 2026-12-18 (polimento visual fiel à captura de referência)

### 13.1 Identidade visual / glassmorphism
- Fundo da janela `#090B18` (azul-marinho quase preto); cards com gradiente `#12132A → #0E0F20`, bordas roxo-azuladas `#2B2650`, cantos arredondados 14px; subcards `#0B0D1D` / borda `#221F42`.
- Barra superior (`MainWindow.xaml`): bloco TACE + "Robotic Process Automation" maiores (18px/10.5px), barra com gradiente e sombra suave, item **Monitor Pro** ocultado para exibir somente os 6 módulos da referência (Monitor ADB, BotLearn, Diagnóstico, Gestão, Configurações, Sobre), botão ativo com fundo roxo `#2D1F5E`, borda `#7C3AED`, texto branco e glow neon (também no menu lateral).
- Etiqueta de versão no canto direito apenas com o número da versão em ciano (`TxtHeaderVersion`), sem prefixo "v".

### 13.2 Layout do módulo (`DiagnosticoView.xaml`)
- Menu lateral responsivo `16* / 84*` com mínimo de 240px, fundo em gradiente vertical e itens com ícones 15px/espaçamento maior; item ativo com gradiente roxo e efeito de iluminação.
- Informações do Aparelho: ilustração 138px; campos em linha (`Label: Valor`) com valores reais e quebra automática.
- Monitores: gauges com 116px, traço 10px e brilho neon (ciano/roxo/azul), fontes centrais maiores, barras por núcleo com 36px, mini gráfico GPU 38px; cada cartão envolvido em `Viewbox` (DownOnly) para manter proporção em telas menores.
- Colunas proporcionais à imagem: info 310px / monitores `1.74*` / matriz `1.82*`.
- Throttling: gráfico 96px, leitura `°C • NORMAL` em 18px e status de throttling 12.5px.
- Matriz de Testes: selos 104px, nome em branco + detalhe em cinza-azulado via `Run`/`DetailSuffix`; botão gradiente roxo → azul → ciano com glow e exibição do tempo da última execução `(mm:ss)` (além do temporizador durante a execução).
- Rodapé proporcional `0.8* / 1.2*` (console ~40%, bateria/atalhos ~60%), como na imagem; console com 116px, abas renomeadas ("Logcat (Cons)", "Terminal ADB", "Dumpsys Battery", "Processos"), entrada de 32px e botões escuros com contorno roxo/neutro; pílula de bateria com fundo `#12142B` e contorno roxo.
- Atalhos `[F1]`…`[F8]` e Parar com fonte 11.5px, bordas coloridas (ciano, âmbar, roxo, azul, vermelho, amarelo, verde, vermelho) e cantos 12px.

### 13.3 Comportamento
- Console carrega o comando preset da aba ativa (Logcat ao conectar um dispositivo), mantendo o campo de entrada com o texto padrão `adb shell dumpsys battery`; linhas do Logcat coloridas por nível (E/F vermelho, W âmbar, I azul-claro, D ciano, V suave).
- Sidebar/nav com efeito de brilho no item selecionado; botão principal mantém o tempo do último diagnóstico concluído.
- **Build TESTE:** `ControleGeral.bat 1` → versão `18.12.2026.0946` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-18/09-46_Plataforma_TACE_DESKTOP_BUILD`; app iniciado e navegação até Diagnóstico validada via UI Automation sem crash.
- **Pendência:** conferência visual final em tela real/tablet físico (captura de tela indisponível no ambiente headless).

---

## 14. Atualização 2026-12-18 — Registros persistentes por aparelho

### 14.1 Armazenamento (`src/ui/Core/DiagnosticoStorage.cs`)
- **Raiz:** `<raiz do app>/logs/diagnosticos/` (`DiagnosticoStorage.BaseDirectory`).
- **Uma pasta por aparelho**, nomeada com nome + número de série + MAC:
  `logs/diagnosticos/<Nome> - SN <Serial> - MAC <MAC>/`
  - Nome sanitizado (sem acentos, caracteres inválidos removidos, máx. 70); serial/MAC sanitizados (`:` → `-`, máx. 40).
  - Reabertura do mesmo aparelho reaproveita a pasta existente pelo número de série (renomeia se o MAC mudar); sem MAC usa o marcador `MAC NAO-LIDO`.
- **Conteúdo da pasta do aparelho:**
  - `perfil.txt` — última identificação completa do aparelho (atualizado a cada conexão).
  - `historico_testes.csv` — todos os testes executados em modo append (`DataHora;Execucao;Tipo;Aparelho;Serial;MAC;Teste;Status;DuracaoMs;Detalhe`), com escaping de `;`/aspas.
  - `estado_atual.txt` — matriz atual dos 12 testes com status, detalhe e resumo (PASSOU/PENDENTE/NÃO FEITO/FALHA/ERRO).
  - `sessoes/<data>_<hora>_<tipo>_<execucao>.txt` — relatório de cada execução completa (`completo`) ou individual (`teste_01`…`teste_12`).
  - `console/console_<data>_<hora>.txt` — exportações do console ADB/Logcat daquele aparelho.
- **Execuções registradas:** `ExecutarTodosAsync` usa id `COMP-yyyyMMdd-HHmmss` (tipo `COMPLETO`) e mede a duração de cada teste com `Stopwatch`; `RunTestIndex` usa `IND-yyyyMMdd-HHmmss-NN` (tipo `INDIVIDUAL`). Ambos gravam linha no CSV, relatório de sessão, estado atual e exibem o caminho da pasta no console. Toda gravação é protegida por `lock` e `try/catch` (não derruba a UI).
- **MAC real:** resolvido em background no snapshot (valor selecionado → banco SQLite por serial → `MacCaptureService.GarantirMacRegistrado` com rate-limit de 5 min → releitura do banco), propagado para `DeviceSnapshot.Mac` e `sel.MAC`.

### 14.2 Interface
- Card **Status da Bateria**: novos botões **Pasta do Aparelho** (abre a pasta do aparelho no Explorer via `DiagnosticoStorage.AbrirPasta`; sem aparelho abre a raiz `logs/diagnosticos`) e **Histórico** (lista no console os últimos 40 registros do CSV do aparelho via `LerHistoricoRecente`, com aviso quando não há aparelho/registros).
- Item **Relatórios** do menu lateral abre a pasta do aparelho selecionado.
- **Exportar** do console grava em `console/` dentro da pasta do aparelho quando há dispositivo selecionado (fallback `logs/diagnostico_<ts>.txt` sem aparelho) e informa o caminho.
- `BtnExecutar` permanece habilitado quando ocioso mesmo sem aparelho; sem seleção valida no clique e orienta no console.
- Barra de conexão reestruturada em `Grid` `Auto/*` com `TextTrimming` e `ToolTip` em `TxtConnDevice`/`TxtConnSub`; pílula de bateria com `TextTrimming`/`ToolTip`; layout de monitores compactado (`TxtTempLimits` inicial `(Mín — | Máx —)`, `TxtRamDetail` `— / —`, gráfico de temperatura 106px) para eliminar cortes/overflow.

### 14.3 Validação e build
- Teste isolado de `DiagnosticoStorage` (projeto temporário fora do repositório, `TACE_DATA_DIR` temporário): criação de pasta com nome+SN+MAC, `perfil.txt`, CSV com escaping, sessão, estado atual, console do aparelho e fallback, `LerHistoricoRecente`, reaproveitamento/renomeação da pasta pelo serial e fallback `MAC NAO-LIDO` — **OK**.
- Build TESTE `ControleGeral.bat 1` → versão `18.12.2026.1006` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-18/10-06_Plataforma_TACE_DESKTOP_BUILD` (build intermediário `1004` em `10-04`).
- App iniciado, navegação até Diagnóstico via UI Automation, botões Histórico/Executar acionados sem aparelho (mensagens no console), sem crescimento de `logs/crash.txt`; `logs/crash.txt` restaurado ao HEAD.
- **Pendência:** validação em tablet físico autorizado (execução real dos 12 testes, resolução de MAC e criação das pastas por aparelho).

---

## 15. Atualização 2026-12-18 — Tela inicial padrão

- **`src/ui/Views/MainWindow.xaml.cs`:** no construtor, a chamada inicial `NavigateToDefaultMonitor()` foi substituída por `NavigateToDiagnostico()`. Ao abrir o TACE (após o `WelcomeWindow` na primeira execução ou direto no boot normal), o módulo **Diagnóstico** é carregado no `MainContent` com o botão **Diagnóstico** destacado no menu superior e o item **Dashboard** ativo no menu lateral.
- **`NavigateToDefaultMonitor()`** permanece disponível para chamadas explícitas; a troca de interface de monitor nas configurações (`OnSettingsChanged`) continua navegando apenas quando o conteúdo atual é `MonitorView`/`MonitorProView`, sem tirar o usuário do Diagnóstico.
- **Build TESTE:** `ControleGeral.bat 1` → versão `18.12.2026.1018` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-18/10-18_Plataforma_TACE_DESKTOP_BUILD`; `dotnet build src/ui/BotRpaUI.csproj -c Debug` também 0 avisos/0 erros.
- **Validação:** app iniciado sem clicar em nenhum menu; via UI Automation confirmados os controles do módulo Diagnóstico já carregados (`BtnExecutar`, `TxtConnDevice`, `TxtBatteryPill`, `BtnHistorico`), `logs/crash.txt` sem crescimento e screenshot da tela inicial confirmando o Diagnóstico aberto com destaque no menu.

---

## 16. Atualização 2026-12-18 — Subpáginas funcionais do menu lateral

### 16.1 Navegação e estrutura
- **`DiagnosticoView.xaml`:** adicionado `PageHost` (Grid.Row=1, RowSpan=2) que hospeda as páginas e oculta `GridDashboardCentral`/`GridDashboardFooter` quando uma subpágina está ativa. Cada subpágina tem cabeçalho próprio (`← Dashboard`, título, subtítulo e pílula do dispositivo) e um card principal; o Dashboard original permanece intacto.
- **`DiagnosticoView.Subpages.cs` (novo partial):** lógica das 11 subpáginas, navegação (`MostrarPagina`, `MostrarDashboard`, `AbrirPaginaSidebarAsync`, `RecarregarPaginaAtivaAsync`), helpers e preferências.
- **`SidebarItem_Click`:** agora navega para a página correspondente ao `Tag` do item e atualiza o destaque ativo na sidebar; os 12 botões receberam `x:Name` (`BtnSidebarInfo`…`BtnSidebarConfig`) para acessibilidade/UI Automation.
- Troca de aparelho ou retorno ao módulo recarrega a subpágina ativa; o cabeçalho da página é atualizado com o dispositivo selecionado.
- **Estilos novos:** `PagePrimaryBtn`, `PageSecondaryBtn`, `PageInputBox` e `PageOutputBox` (saída monoespaçada com rolagem vertical/horizontal).

### 16.2 Subpáginas e funcionalidades (dados reais via ADB; sem aparelho exibem `—`/orientação)
1. **Informações do Dispositivo:** snapshot base + identificador do build, fingerprint, arquitetura (ABI), bootloader, tipo de build, plataforma/board, kernel (`uname -a`), uptime e IP Wi-Fi; botões **Atualizar**, **Copiar** e **Exportar**.
2. **Diagnóstico de Bateria:** `dumpsys battery` + `cycle_count`; resumo de nível, status, saúde, tensão, ciclos, presente, temperatura, AC/USB e tecnologia; **Atualizar**, **Teste de Desgaste** (teste 3) e **Exportar**.
3. **Monitor de CPU & Memória:** cartões de uso de CPU, RAM (usada/total), temperatura e GPU + saída de `dumpsys cpuinfo`, `/proc/meminfo`, `uptime` e `/proc/loadavg`; **Atualizar** e **Exportar**.
4. **Armazenamento & Arquivos:** `df -h` (fallback `df -k`), campo de caminho (`/sdcard` padrão), listagem `ls -la` (até 200 linhas), **Teste de Velocidade** (teste 5) e **Exportar**.
5. **Testes de Tela & Sensores:** resumo de resolução, densidade, contagem de sensores, localização, Bluetooth e Wi-Fi + saída bruta; botões para os testes **Tela & Touchscreen** (2), **Calibração de Sensores** (6), **Teste de GPS** (9) e **Motor de Vibração** (11), além de **Atualizar Dados**.
6. **Gerenciador de Apps:** `pm list packages` com filtro **Terceiros** (`-3`), **Sistema** (`-s`) ou **Todos**, busca por nome, contagem de exibidos/total, **Listar**, **Detalhes** (`dumpsys package <pacote>` com validação do nome) e **Exportar Lista**.
7. **Terminal & Shell ADB:** terminal colorido com histórico (setas ↑/↓), 6 presets (Propriedades do Produto, Pacotes de Terceiros, Rede/IP, Processos, Bateria, Armazenamento), entrada de comando com Enter, **Executar**, **Limpar** e **Exportar**; normaliza prefixo `adb shell`.
8. **Analisador de Logcat:** `logcat -d -t 600`, filtro por nível (Todos/ERRO/AVISO/INFO/DEBUG/VERBOSO), busca por texto, contadores por nível, renderização colorida, **Aplicar Filtro**, **Atualizar** e **Exportar**.
9. **Relatórios de Diagnóstico:** exibe pasta do aparelho, histórico CSV recente, sessões salvas (30 mais recentes), contagem de consoles e estado atual; **Atualizar**, **Abrir Pasta**, **Salvar Estado Atual** e **Exportar Console**. Sem aparelho lista as pastas de aparelhos já registradas em `logs/diagnosticos/`.
10. **Ferramentas & Utilitários:** 8 consultas rápidas (Info USB, Rede/IP, Tela, Uptime/Carga CPU, Build/Produto, Sensores, Memória, Propriedades de Energia), **Copiar** e **Exportar**.
11. **Configurações:** caminho base dos registros, pasta do aparelho, **Abrir Pasta de Registros**, **Pasta do Aparelho**, **Limpar Console**, **Restaurar Padrões** e preferências em `logs/diagnosticos/config_diagnostico.txt` (`auto_refresh`, `confirm_reboot`): atualização automática dos monitores (2 s, aplicada somente no Dashboard) e confirmação antes de reiniciar (aplicada em `BtnQuickReboot_Click`).

### 16.3 Execução de testes e exportações
- Botões de teste das subpáginas reutilizam `ExecuteTest`/`ExecutarTesteIndividualAsync`, medindo duração e registrando em `historico_testes.csv`, `estado_atual.txt`, sessão individual e atualizando a matriz do Dashboard.
- Exportações das subpáginas gravam `<prefixo>_<data>_<hora>.txt` na pasta do aparelho (fallback `logs/` sem aparelho selecionado) via `SalvarTextoNoAparelho`.

### 16.4 Validação e build
- `dotnet build src/ui/BotRpaUI.csproj -c Debug` → **0 avisos / 0 erros**.
- Build TESTE oficial `ControleGeral.bat 1` → versões `18.12.2026.1029` (auditoria `docs/registros/2026-12-18/10-29_Plataforma_TACE_DESKTOP_BUILD`) e `18.12.2026.1031` (`10-31_Plataforma_TACE_DESKTOP_BUILD`, build final com os `x:Name` da sidebar) — **0 warnings / 0 errors**.
- Validação UI Automation (sem aparelho): os 11 submenus abriram a página correta (título + conteúdo) e o Dashboard foi restaurado ao final; ações seguras executadas sem crash (Atualizar Info/Bateria/Performance/Storage/Tela, Listar Apps, preset "Rede / IP" no Terminal, Aplicar Filtro no Logcat, Atualizar Relatórios, ferramenta "Info USB" exibindo a orientação de conectar aparelho). `logs/crash.txt` sem crescimento; screenshots de Info, Configurações e Dashboard conferidos.
- **Pendência:** validação em tablet físico autorizado (dados reais, execução dos testes pelas subpáginas, exportações e registros por aparelho) e conferência visual das 11 páginas em tela física.

---

## 17. Atualização 2026-12-18 — Diagnóstico como primeiro item do menu superior

- **`src/ui/Views/MainWindow.xaml`:** ordem dos módulos na barra superior alterada para **Diagnóstico**, Monitor ADB, BotLearn, Gestão, Configurações, Sobre (Monitor Pro permanece oculto). A navegação, os handlers e o destaque do botão ativo seguem inalterados; como o Diagnóstico continua sendo a tela inicial, ele já abre como primeiro item e destacado.
- **Build TESTE:** `ControleGeral.bat 1` → versão `18.12.2026.1046` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-18/10-46_Plataforma_TACE_DESKTOP_BUILD`.
- **Validação:** app iniciado e verificado via UI Automation que os botões do menu superior aparecem na ordem `Diagnóstico → Monitor ADB → BotLearn → Gestão → Configurações → Sobre`; screenshot da tela inicial confirma o Diagnóstico como primeiro item, ativo, com o Dashboard carregado; `logs/crash.txt` sem crescimento.

---

## 18. Atualização 2026-12-18 — Card de Throttling/Temperatura responsivo

- **Problema:** o card "Throttling da CPU e Temperatura" transbordava visualmente em janelas/escalas diferentes — o gráfico `TmpChart` tinha altura fixa de 96px dentro de uma linha `*`, e o bloco de textos à direita estourava a largura, sobrepondo/saindo do card.
- **`src/ui/Views/DiagnosticoView.xaml`:**
  - Card com `ClipToBounds="True"`; gráfico `TmpChart` sem altura fixa, esticando (`VerticalAlignment`/`HorizontalAlignment="Stretch"`) com `SizeChanged="TmpChart_SizeChanged"`.
  - Bloco de textos à direita em `Viewbox` (`Stretch="Uniform"`, `StretchDirection="DownOnly"`) para reduzir proporcionalmente em larguras menores sem cortar nem transbordar.
  - Colunas do conteúdo `1.35*` / `*` e `TextTrimming` no título; `GpuChart` também recebeu `SizeChanged="GpuChart_SizeChanged"` para redesenhar ao mudar de tamanho.
- **`src/ui/Views/DiagnosticoView.xaml.cs`:** novos handlers `TmpChart_SizeChanged` e `GpuChart_SizeChanged` redesenham o gráfico com os dados reais de `_tempHistory`/`_gpuHistory` a cada alteração de tamanho, mantendo eixo e limites corretos.
- **Build/validação:** `dotnet build src/ui/BotRpaUI.csproj -c Debug` → **0 avisos / 0 erros**; build TESTE oficial `ControleGeral.bat 1` → versão `18.12.2026.1050` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-18/10-50_Plataforma_TACE_DESKTOP_BUILD`. App iniciado e screenshot do Dashboard conferido: gráfico e textos do card ficam dentro dos limites do card, sem sobreposição; `logs/crash.txt` sem crescimento.
- **Pendência:** conferir o card em tablet/notebook físico em diferentes escalas de tela e com o aparelho conectado (valores reais de temperatura/throttling).

---

## 19. Atualização 2026-12-19 — Console ADB/Logcat removido do Dashboard

- **Motivo:** o console ADB/Logcat embutido no rodapé do Dashboard apresentava falhas/instabilidade quando um tablet era conectado e autorizado via ADB.
- **`src/ui/Views/DiagnosticoView.xaml`:** o card do console foi removido do rodapé do Dashboard; a linha inferior agora contém somente **Status da Bateria** (botões Pasta do Aparelho/Histórico + pílula de bateria) e os atalhos `[F1]`–`[F8]`/Parar. As subpáginas **Terminal & Shell ADB** (`PageTerminal`/`RtbPageTerminal`) e **Analisador de Logcat** (`PageLogcat`/`RtbPageLogcat`) permanecem intactas no `PageHost`.
- **`src/ui/Views/DiagnosticoView.xaml.cs`:** removido todo o código de UI do console do Dashboard (`AtualizarAbas`, `BtnTabLogcat/Terminal/Dumpsys/Processos`, `SelectConsoleTab`, `TabCommand`, `LoadConsoleTabAsync`, `BtnEnviar_Click`, `EnviarComandoAtualAsync`, `TxtCmd_KeyDown`, `BtnLimparConsole_Click`, `_consoleTab`, `_consoleLoadedSerial` e a carga automática de Logcat ao conectar dispositivo). `AppendConsole`/`ClearConsole` passaram a operar apenas no buffer interno `_consoleBuffer` (sem `RtbConsole`); `NormalizeDeviceCommand` e `RunConsoleCommandAsync` foram mantidos para as ações rápidas Reiniciar/Print. O botão **Histórico** agora exibe os últimos 40 testes registrados em `MessageBox` em vez de escrever em um console invisível.
- **`src/ui/Views/DiagnosticoView.Subpages.cs`:** removida a referência à subpágina **Configurações** (`PageConfig`, `ConfigDiagnosticoPath`, `CarregarConfigDiagnostico`, `AtualizarTextosConfig`, handlers `ChkPageConfig_*`/`BtnPageConfig_*` e `case "config"`), pois o XAML restaurado do Dashboard possui 10 subpáginas (sem `PageConfig`) e 11 itens no menu lateral; `_cfgAutoRefresh`/`_cfgConfirmReboot` continuam com os padrões (`true`). Removidas duplicações de `ValorOuTraco` e `ParseWifiIp` (mantidas em `DiagnosticoView.xaml.cs`).
- **Recuperação de arquivos:** durante o trabalho houve um reset concorrente do diretório de trabalho; os arquivos do módulo (`DiagnosticoView.xaml`, `DiagnosticoView.xaml.cs`, `DiagnosticoView.Subpages.cs`, `DiagnosticoStorage.cs`, `MainWindow.xaml(.cs)`, `src/api.c`, `DIAGNOSTICO.md`, `memoria_bot_rpa.md`, `config/version.txt`) foram restaurados a partir dos snapshots do OpenCode antes da remoção do console, e o módulo foi recompilado com 0 erros.
- **Build/validação:** `dotnet build src/ui/BotRpaUI.csproj -c Debug` → **0 avisos / 0 erros**; build TESTE oficial `ControleGeral.bat 1` → versão `19.12.2026.1044` — **0 warnings / 0 errors**; auditoria em `docs/registros/2026-12-19/10-44_Plataforma_TACE_DESKTOP_BUILD`.
- **Pendência:** conferir em tablet físico conectado que o Dashboard permanece estável sem o console e que Terminal/Logcat continuam funcionando nas subpáginas.

---

## 20. Atualização 2026-12-19 — Submódulos mais visuais (nomenclatura simplificada)

- **Motivo:** os nomes das subpáginas estavam técnicos demais para o usuário final.
- **Sidebar / Títulos simplificados** (menos jargão, mais familiaridade):
  - "Informações do Dispositivo" → **Informações do Aparelho**
  - "Diagnóstico de Bateria" → **Bateria**
  - "Monitor de CPU & Memória" → **CPU e Memória**
  - "Armazenamento & Arquivos" → **Armazenamento**
  - "Testes de Tela & Sensores" → **Tela e Sensores**
  - "Gerenciador de Apps" → **Aplicativos**
  - "Terminal & Shell ADB" → **Terminal ADB**
  - "Analisador de Logcat" → **Logcat**
  - "Relatórios de Diagnóstico" → **Diagnósticos**
  - "Ferramentas & Utilitários" → **Ferramentas**
- **Subpágina Configurações removida** do menu lateral e da lógica (`PageConfig`, `ConfigDiagnosticoPath`, handlers).
- **Build/validação:** `dotnet build` → 0 avisos/0 erros.