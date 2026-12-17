# Módulo Diagnóstico — TACE

Registro de criação e de todas as alterações do módulo **Diagnóstico** (painel completo de inspeção do equipamento via ADB) e dos ajustes relacionados no projeto TACE.

- **Projeto:** TACE — Tablet Auditor & Configurator for Education (motor C `BotEngine.dll` + UI WPF `TACEui.exe`)
- **Autor da implementação:** Jordan Araujo
- **Última versão compilada:** `17.12.2026.1554` (RELEASE)
- **Local dos binários:** `data/output/` (TESTE) e `TACE_Release/` (portátil)

---

## 1. Visão geral

O Diagnóstico é um módulo do menu superior (ao lado de Monitor ADB, BotLearn, Gestão, Configurações e Sobre). Exibe um painel único de tela com:

- Seletor de equipamento conectado por ADB (somente aparelhos autorizados).
- Informações reais do dispositivo.
- Monitores de desempenho em tempo real (CPU, RAM, GPU, temperatura/throttling).
- Matriz de 13 testes automatizados (somente leitura, sem alterar o aparelho).
- Console ADB/Logcat com abas, comando customizado e exportação.
- Resumo de bateria e atalhos de função `[F1]`–`[F8]` + Parar `[ESC/ESP]`.
- Ações rápidas: Atualizar, Reiniciar, Print (screencap); Wi-Fi e Espelhamento em desenvolvimento.

Todas as operações são **somente leitura** (exceto os botões explícitos de Reiniciar/Print, que agem no aparelho após confirmação/intenção de captura).

---

## 2. Arquivos

| Arquivo | Função |
|---|---|
| `src/ui/Views/DiagnosticoView.xaml` | Layout (GUI) do módulo |
| `src/ui/Views/DiagnosticoView.xaml.cs` | Lógica: P/Invoke do motor, testes, monitores, console, atalhos |
| `src/ui/Views/MainWindow.xaml` | Botão de menu `Diagnóstico` entre BotLearn e Gestão |
| `src/ui/Views/MainWindow.xaml.cs` | Campo `_diagnosticoView`, navegação `NavigateToDiagnostico()`, destaque no menu, roteamento de atalhos de teclado |
| `memoria de desenvolvimento/memoria_bot_rpa.md` | Histórico cronológico (entradas 2026-12-15 e 2026-12-17) |
| `docs/registros/2026-12-17/` | Logs de build/auditoria das versões |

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
| RELEASE | `17.12.2026.1501` / `1545` / `1554` | OK |
| Execução | — | App inicia sem crash (10–12s+), `anti_crash.log` só inicialização |

Auditorias: `docs/registros/2026-12-17/14-57` … `15-54`.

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