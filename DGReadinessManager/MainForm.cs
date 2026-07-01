using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DGReadinessManager
{
    internal sealed class MainForm : Form
    {
        private readonly DataGridView statusGrid = new DataGridView();
        private readonly RichTextBox logTextBox = new RichTextBox();
        private readonly CheckBox deviceGuardCheckBox = new CheckBox();
        private readonly CheckBox credentialGuardCheckBox = new CheckBox();
        private readonly CheckBox hvciCheckBox = new CheckBox();
        private readonly Button refreshButton = new Button();
        private readonly Button readyButton = new Button();
        private readonly Button capableButton = new Button();
        private readonly Button enableButton = new Button();
        private readonly Button disableButton = new Button();
        private readonly Button cancelButton = new Button();
        private readonly Button clearLogButton = new Button();
        private readonly Button restartButton = new Button();
        private readonly Label statusLabel = new Label();
        private readonly PowerShellRunner runner = new PowerShellRunner();

        private CancellationTokenSource activeOperation;

        private enum LogKind
        {
            Normal,
            Muted,
            Header,
            Success,
            Warning,
            Error,
            Command
        }

        public MainForm()
        {
            Text = "Менеджер защит Windows";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1040, 760);
            Size = new Size(1180, 820);
            Font = new Font("Segoe UI", 9F);

            BuildLayout();
            WireEvents();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            await RefreshStateAsync();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (activeOperation != null)
            {
                DialogResult result = MessageBox.Show(
                    this,
                    "Операция ещё выполняется. Остановить процесс PowerShell и закрыть программу?",
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (result != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                activeOperation.Cancel();
            }

            base.OnFormClosing(e);
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(12)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 46F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 54F));
            Controls.Add(root);

            TableLayoutPanel header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));

            Panel titlePanel = new Panel { Dock = DockStyle.Fill };
            Label title = new Label
            {
                AutoSize = true,
                Text = "Менеджер защит Windows",
                Font = new Font(Font.FontFamily, 16F, FontStyle.Bold),
                Location = new Point(0, 3)
            };
            Label subtitle = new Label
            {
                AutoSize = true,
                Text = "Device Guard, Credential Guard, HVCI, VBS",
                ForeColor = Color.DimGray,
                Location = new Point(2, 35)
            };
            statusLabel.AutoSize = false;
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.TextAlign = ContentAlignment.MiddleRight;
            titlePanel.Controls.Add(title);
            titlePanel.Controls.Add(subtitle);
            header.Controls.Add(titlePanel, 0, 0);
            header.Controls.Add(statusLabel, 1, 0);
            root.Controls.Add(header, 0, 0);

            ConfigureStatusGrid();
            root.Controls.Add(statusGrid, 0, 1);

            GroupBox actions = new GroupBox
            {
                Dock = DockStyle.Fill,
                Text = "Операции"
            };
            root.Controls.Add(actions, 0, 2);

            TableLayoutPanel actionsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(10)
            };
            actionsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
            actionsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            actionsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            actions.Controls.Add(actionsLayout);

            TableLayoutPanel buttonLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 7,
                RowCount = 1
            };
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
            buttonLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionsLayout.Controls.Add(buttonLayout, 0, 0);

            refreshButton.Text = "Обновить";
            readyButton.Text = "Проверить";
            capableButton.Text = "Проверка совместимости";
            enableButton.Text = "Включить";
            disableButton.Text = "Отключить";
            cancelButton.Text = "Остановить";
            clearLogButton.Text = "Очистить журнал";

            Button[] buttons = { refreshButton, readyButton, capableButton, enableButton, disableButton, cancelButton, clearLogButton };
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Dock = DockStyle.Fill;
                buttons[i].Margin = new Padding(0, 0, 8, 0);
                buttonLayout.Controls.Add(buttons[i], i, 0);
            }

            TableLayoutPanel optionsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1
            };
            optionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230F));
            optionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210F));
            optionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230F));
            optionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionsLayout.Controls.Add(optionsLayout, 0, 1);

            deviceGuardCheckBox.Text = "Device Guard / Config-CI";
            credentialGuardCheckBox.Text = "Credential Guard";
            hvciCheckBox.Text = "HVCI / целостность памяти";

            CheckBox[] options = { deviceGuardCheckBox, credentialGuardCheckBox, hvciCheckBox };
            for (int i = 0; i < options.Length; i++)
            {
                options[i].AutoSize = true;
                options[i].Dock = DockStyle.Fill;
                options[i].TextAlign = ContentAlignment.MiddleLeft;
                optionsLayout.Controls.Add(options[i], i, 0);
            }

            Label hint = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Если не выбрать ни один компонент, операция будет выполнена для всего набора DG + CG + HVCI.",
                ForeColor = Color.DimGray,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            optionsLayout.Controls.Add(hint, 3, 0);

            Label warning = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Отключение меняет HKLM, компоненты Hyper-V/DISM и может подготовить UEFI opt-out для VBS/LSA. Для применения часто нужен перезапуск.",
                ForeColor = Color.FromArgb(128, 64, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            actionsLayout.Controls.Add(warning, 0, 2);

            TableLayoutPanel logHeader = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160F));

            Label logLabel = new Label
            {
                Text = "Журнал",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 10F, FontStyle.Bold)
            };
            restartButton.Text = "Перезагрузить";
            restartButton.Dock = DockStyle.Fill;
            restartButton.Margin = new Padding(8, 0, 0, 4);
            logHeader.Controls.Add(logLabel, 0, 0);
            logHeader.Controls.Add(restartButton, 1, 0);
            root.Controls.Add(logHeader, 0, 3);

            logTextBox.Dock = DockStyle.Fill;
            logTextBox.ScrollBars = RichTextBoxScrollBars.Both;
            logTextBox.WordWrap = false;
            logTextBox.ReadOnly = true;
            logTextBox.Font = new Font("Consolas", 9F);
            logTextBox.BackColor = Color.FromArgb(250, 250, 250);
            logTextBox.BorderStyle = BorderStyle.FixedSingle;
            logTextBox.HideSelection = false;
            root.Controls.Add(logTextBox, 0, 4);
        }

        private void ConfigureStatusGrid()
        {
            statusGrid.Dock = DockStyle.Fill;
            statusGrid.AllowUserToAddRows = false;
            statusGrid.AllowUserToDeleteRows = false;
            statusGrid.AllowUserToResizeRows = false;
            statusGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            statusGrid.BackgroundColor = SystemColors.Window;
            statusGrid.BorderStyle = BorderStyle.Fixed3D;
            statusGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            statusGrid.MultiSelect = false;
            statusGrid.ReadOnly = true;
            statusGrid.RowHeadersVisible = false;
            statusGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

            statusGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Компонент",
                FillWeight = 25F,
                Name = "Component"
            });
            statusGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Состояние",
                FillWeight = 22F,
                Name = "State"
            });
            statusGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Детали",
                FillWeight = 53F,
                Name = "Detail"
            });
        }

        private void WireEvents()
        {
            refreshButton.Click += async delegate { await RefreshStateAsync(); };
            readyButton.Click += async delegate { await RunReadinessToolAsync("-Ready", "Проверка состояния"); };
            capableButton.Click += async delegate { await RunReadinessToolAsync("-Capable", "Проверка совместимости"); };
            enableButton.Click += async delegate { await RunReadinessToolAsync("-Enable", "Включение защит"); };
            disableButton.Click += async delegate { await DisableSelectedAsync(); };
            cancelButton.Click += delegate
            {
                if (activeOperation != null)
                {
                    AppendLog("Запрошена остановка операции.", LogKind.Warning);
                    activeOperation.Cancel();
                }
            };
            clearLogButton.Click += delegate { logTextBox.Clear(); };
            restartButton.Click += delegate { RestartComputerWithConfirmation(); };
        }

        private async Task RefreshStateAsync()
        {
            SetBusy(true, "Обновление состояния...");
            try
            {
                ProtectionSnapshot snapshot = await Task.Run(delegate { return SystemProbe.Capture(); });
                statusGrid.Rows.Clear();

                foreach (StatusItem item in snapshot.Items)
                {
                    int index = statusGrid.Rows.Add(item.Component, item.State, item.Detail);
                    ApplyRowStyle(statusGrid.Rows[index], item.Severity);
                }

                statusLabel.Text = string.Format(
                    "Снимок: {0:yyyy-MM-dd HH:mm:ss} | Администратор: {1}",
                    snapshot.CapturedAt,
                    Program.IsAdministrator() ? "да" : "нет");
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось обновить состояние: " + ex.Message, LogKind.Error);
                statusLabel.Text = "Ошибка обновления";
            }
            finally
            {
                SetBusy(false, "Готово");
            }
        }

        private async Task DisableSelectedAsync()
        {
            string selection = DescribeSelection();
            string message = IsFullSelection()
                ? "Будет запущено полное отключение DG/CG/HVCI. Скрипт может отключить компоненты Hyper-V и подготовить SecConfig.efi opt-out для UEFI-переменных VBS/LSA."
                : "Будет запущено отключение выбранных компонентов: " + selection + ".";

            DialogResult result = MessageBox.Show(
                this,
                message + Environment.NewLine + Environment.NewLine + "Продолжить?",
                "Подтверждение отключения",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result != DialogResult.Yes)
            {
                return;
            }

            await RunReadinessToolAsync("-Disable", "Отключение защит");
        }

        private async Task RunReadinessToolAsync(string actionSwitch, string title)
        {
            if (activeOperation != null)
            {
                MessageBox.Show(this, "Дождитесь завершения текущей операции.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (actionSwitch == "-Capable")
            {
                DialogResult confirm = MessageBox.Show(
                    this,
                    "Полная проверка совместимости от Microsoft может записывать capability-ключи и включать Driver Verifier для проверки драйверов. Запустить проверку?",
                    "Проверка совместимости",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information,
                    MessageBoxDefaultButton.Button2);

                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            string scriptPath = FindToolFile("DG_Readiness_Tool_v3.6.ps1");
            if (scriptPath == null)
            {
                MessageBox.Show(this, "Не найден DG_Readiness_Tool_v3.6.ps1 рядом с программой или в родительской папке.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            List<List<string>> argumentSets = BuildScriptArgumentSets(actionSwitch);

            activeOperation = new CancellationTokenSource();
            SetBusy(true, title + "...");
            AppendLog("");
            AppendLog(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + title + " | " + DescribeSelection(), LogKind.Header);

            try
            {
                foreach (List<string> args in argumentSets)
                {
                    activeOperation.Token.ThrowIfCancellationRequested();

                    AppendLog("");
                    AppendLog("Параметры запуска: " + string.Join(" ", args.ToArray()), LogKind.Command);

                    CommandResult result = await runner.RunScriptAsync(
                        scriptPath,
                        args,
                        AppendToolLogFromWorker,
                        activeOperation.Token);

                    AppendLog("Код завершения: " + result.ExitCode, result.ExitCode == 0 ? LogKind.Success : LogKind.Error);
                }
            }
            catch (OperationCanceledException)
            {
                AppendLog("Операция остановлена.", LogKind.Warning);
            }
            catch (Exception ex)
            {
                AppendLog("Операция завершилась ошибкой: " + ex.Message, LogKind.Error);
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                activeOperation.Dispose();
                activeOperation = null;
                SetBusy(false, "Готово");
                await RefreshStateAsync();
            }
        }

        private List<List<string>> BuildScriptArgumentSets(string actionSwitch)
        {
            List<List<string>> argumentSets = new List<List<string>>();
            List<string> selectedSwitches = GetSelectedFeatureSwitches();

            if (selectedSwitches.Count == 0)
            {
                argumentSets.Add(BuildSingleArgumentSet(actionSwitch, null));
                return argumentSets;
            }

            foreach (string selectedSwitch in selectedSwitches)
            {
                argumentSets.Add(BuildSingleArgumentSet(actionSwitch, selectedSwitch));
            }

            return argumentSets;
        }

        private List<string> BuildSingleArgumentSet(string actionSwitch, string featureSwitch)
        {
            List<string> args = new List<string> { actionSwitch };

            if (!string.IsNullOrEmpty(featureSwitch))
            {
                args.Add(featureSwitch);
            }

            return args;
        }

        private List<string> GetSelectedFeatureSwitches()
        {
            List<string> switches = new List<string>();

            if (deviceGuardCheckBox.Checked)
            {
                switches.Add("-DG");
            }

            if (credentialGuardCheckBox.Checked)
            {
                switches.Add("-CG");
            }

            if (hvciCheckBox.Checked)
            {
                switches.Add("-HVCI");
            }

            return switches;
        }

        private bool IsFullSelection()
        {
            return GetSelectedFeatureSwitches().Count == 0;
        }

        private string DescribeSelection()
        {
            List<string> names = new List<string>();

            if (deviceGuardCheckBox.Checked)
            {
                names.Add("Device Guard / Config-CI");
            }

            if (credentialGuardCheckBox.Checked)
            {
                names.Add("Credential Guard");
            }

            if (hvciCheckBox.Checked)
            {
                names.Add("HVCI / целостность памяти");
            }

            return names.Count == 0 ? "весь набор DG + CG + HVCI" : string.Join(", ", names.ToArray());
        }

        private static string FindToolFile(string fileName)
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDirectory, fileName),
                Path.Combine(Environment.CurrentDirectory, fileName),
                Path.Combine(baseDirectory, "..", fileName),
                Path.Combine(baseDirectory, "..", "..", fileName),
                Path.Combine(baseDirectory, "..", "..", "..", fileName)
            };

            foreach (string candidate in candidates)
            {
                string fullPath = Path.GetFullPath(candidate);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }

            return null;
        }

        private void SetBusy(bool busy, string statusText)
        {
            refreshButton.Enabled = !busy;
            readyButton.Enabled = !busy;
            capableButton.Enabled = !busy;
            enableButton.Enabled = !busy;
            disableButton.Enabled = !busy;
            deviceGuardCheckBox.Enabled = !busy;
            credentialGuardCheckBox.Enabled = !busy;
            hvciCheckBox.Enabled = !busy;
            restartButton.Enabled = !busy;
            cancelButton.Enabled = busy;

            if (!string.IsNullOrEmpty(statusText))
            {
                statusLabel.Text = statusText;
            }
        }

        private void AppendToolLogFromWorker(string line)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendToolLog), line);
            }
            else
            {
                AppendToolLog(line);
            }
        }

        private void AppendLog(string line)
        {
            AppendLog(line, LogKind.Normal);
        }

        private void AppendLog(string line, LogKind kind)
        {
            if (logTextBox.TextLength > 0)
            {
                AppendColoredText(Environment.NewLine, LogKind.Normal);
            }

            AppendColoredText(line, kind);
        }

        private void AppendToolLog(string rawLine)
        {
            string line = NormalizeToolLogLine(rawLine);
            if (string.IsNullOrWhiteSpace(line) || ShouldSkipToolLogLine(line))
            {
                return;
            }

            AppendLog(line, ClassifyToolLogLine(line));
        }

        private void AppendColoredText(string text, LogKind kind)
        {
            logTextBox.SelectionStart = logTextBox.TextLength;
            logTextBox.SelectionLength = 0;
            logTextBox.SelectionColor = GetLogColor(kind);
            logTextBox.SelectionFont = GetLogFont(kind);
            logTextBox.AppendText(text);
            logTextBox.SelectionColor = logTextBox.ForeColor;
            logTextBox.SelectionFont = logTextBox.Font;
            logTextBox.ScrollToCaret();
        }

        private Font GetLogFont(LogKind kind)
        {
            if (kind == LogKind.Header)
            {
                return new Font(logTextBox.Font, FontStyle.Bold);
            }

            return logTextBox.Font;
        }

        private static Color GetLogColor(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Header:
                    return Color.FromArgb(45, 74, 120);
                case LogKind.Success:
                    return Color.FromArgb(20, 120, 62);
                case LogKind.Warning:
                    return Color.FromArgb(156, 93, 0);
                case LogKind.Error:
                    return Color.FromArgb(180, 42, 42);
                case LogKind.Command:
                    return Color.FromArgb(95, 95, 95);
                case LogKind.Muted:
                    return Color.FromArgb(120, 120, 120);
                default:
                    return Color.FromArgb(35, 35, 35);
            }
        }

        private static string NormalizeToolLogLine(string rawLine)
        {
            string line = (rawLine ?? string.Empty).Trim();
            Match stepMatch = Regex.Match(line, @"^=+\s*Step\s+(\d+)\s+(.+?)\s*=+$", RegexOptions.IgnoreCase);
            if (stepMatch.Success)
            {
                return "Шаг " + stepMatch.Groups[1].Value + ": " + stepMatch.Groups[2].Value.Trim();
            }

            return line;
        }

        private static bool ShouldSkipToolLogLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return true;
            }

            string normalized = line.Trim();
            string lower = normalized.ToLowerInvariant();

            if (normalized.Trim('#', ' ').Length == 0)
            {
                return true;
            }

            return lower.StartsWith("readiness tool version")
                || lower.StartsWith("tool to check if your device")
                || lower.StartsWith("os and hardware requirements")
                || lower.StartsWith("1. os skus:")
                || lower.StartsWith("2. hardware:")
                || lower.StartsWith("to learn more please visit:")
                || lower.StartsWith("to learn more about required hardware")
                || lower.StartsWith("log file with details is found here:")
                || lower.StartsWith("usage: dg_readiness")
                || lower.StartsWith("helpful resources:");
        }

        private static LogKind ClassifyToolLogLine(string line)
        {
            string lower = line.ToLowerInvariant();

            if (lower.Contains("error")
                || lower.Contains("failed")
                || lower.Contains("not compatible")
                || lower.Contains("unsupported")
                || lower.Contains("absent / not enabled")
                || lower.Contains("не удалось")
                || lower.Contains("ошибка"))
            {
                return LogKind.Error;
            }

            if (lower.Contains("warning")
                || lower.Contains("please reboot")
                || lower.Contains("please restart")
                || lower.Contains("please disable")
                || lower.Contains("please check")
                || lower.Contains("not fully compatible")
                || lower.Contains("not enabled")
                || lower.Contains("not running"))
            {
                return LogKind.Warning;
            }

            if (lower.Contains("success")
                || lower.Contains("successful")
                || lower.Contains("can be enabled")
                || lower.Contains("ready")
                || lower.Contains("enabled and running")
                || lower.Contains("operation completed successfully"))
            {
                return LogKind.Success;
            }

            if (lower.StartsWith("шаг ")
                || lower.StartsWith("checking ")
                || lower.StartsWith("enabling ")
                || lower.StartsWith("disabling ")
                || lower.StartsWith("setting ")
                || lower.StartsWith("deleting "))
            {
                return LogKind.Command;
            }

            return LogKind.Normal;
        }

        private void RestartComputerWithConfirmation()
        {
            if (activeOperation != null)
            {
                MessageBox.Show(this, "Дождитесь завершения текущей операции перед перезагрузкой.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            DialogResult result = MessageBox.Show(
                this,
                "Компьютер будет немедленно перезагружен. Все несохранённые данные в открытых программах могут быть потеряны." + Environment.NewLine + Environment.NewLine + "Перезагрузить сейчас?",
                "Подтверждение перезагрузки",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (result != DialogResult.Yes)
            {
                return;
            }

            try
            {
                AppendLog("");
                AppendLog("Запрошена перезагрузка компьютера.");

                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = "shutdown.exe",
                    Arguments = "/r /t 0",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось запустить перезагрузку: " + ex.Message);
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void ApplyRowStyle(DataGridViewRow row, StatusSeverity severity)
        {
            switch (severity)
            {
                case StatusSeverity.Good:
                    row.DefaultCellStyle.BackColor = Color.FromArgb(232, 247, 237);
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(20, 91, 48);
                    break;
                case StatusSeverity.Warning:
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 247, 225);
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(116, 75, 0);
                    break;
                case StatusSeverity.Bad:
                    row.DefaultCellStyle.BackColor = Color.FromArgb(253, 235, 235);
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(145, 35, 35);
                    break;
                case StatusSeverity.Unknown:
                    row.DefaultCellStyle.BackColor = Color.FromArgb(242, 242, 242);
                    row.DefaultCellStyle.ForeColor = Color.DimGray;
                    break;
                default:
                    row.DefaultCellStyle.BackColor = Color.White;
                    row.DefaultCellStyle.ForeColor = Color.Black;
                    break;
            }
        }
    }
}
