using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DGReadinessManager
{
    internal sealed class CommandResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
    }

    internal sealed class PowerShellRunner
    {
        public async Task<CommandResult> RunScriptAsync(
            string scriptPath,
            IEnumerable<string> scriptArguments,
            Action<string> onLine,
            CancellationToken cancellationToken)
        {
            if (!File.Exists(scriptPath))
            {
                throw new FileNotFoundException("Скрипт PowerShell не найден.", scriptPath);
            }

            StringBuilder output = new StringBuilder();
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = BuildArguments(scriptPath, scriptArguments),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(scriptPath)
            };

            using (Process process = new Process())
            {
                process.StartInfo = startInfo;
                process.EnableRaisingEvents = true;

                process.OutputDataReceived += (sender, args) => AppendLine(args.Data, output, onLine);
                process.ErrorDataReceived += (sender, args) => AppendLine(args.Data, output, onLine);

                if (!process.Start())
                {
                    throw new InvalidOperationException("Не удалось запустить процесс PowerShell.");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using (cancellationToken.Register(delegate
                {
                    TryKill(process);
                }))
                {
                    await Task.Run(delegate { process.WaitForExit(); }, cancellationToken).ConfigureAwait(false);
                }

                return new CommandResult
                {
                    ExitCode = process.ExitCode,
                    Output = output.ToString()
                };
            }
        }

        private static void AppendLine(string line, StringBuilder output, Action<string> onLine)
        {
            if (line == null)
            {
                return;
            }

            lock (output)
            {
                output.AppendLine(line);
            }

            if (onLine != null)
            {
                onLine(line);
            }
        }

        private static string BuildArguments(string scriptPath, IEnumerable<string> scriptArguments)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("-NoProfile -ExecutionPolicy Bypass -File ");
            builder.Append(Quote(scriptPath));

            foreach (string argument in scriptArguments)
            {
                builder.Append(' ');
                builder.Append(Quote(argument));
            }

            return builder.ToString();
        }

        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "\"\"";
            }

            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch
            {
                // Процесс мог уже завершиться.
            }
        }
    }
}
