using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Text;

namespace DGReadinessManager
{
    internal static class SystemProbe
    {
        public static ProtectionSnapshot Capture()
        {
            ProtectionSnapshot snapshot = new ProtectionSnapshot { CapturedAt = DateTime.Now };

            AddOsInfo(snapshot);
            snapshot.Add(
                "Права администратора",
                Program.IsAdministrator() ? "Да" : "Нет",
                Program.IsAdministrator() ? "Программа запущена с повышенными правами." : "Операции включения и отключения требуют прав администратора.",
                Program.IsAdministrator() ? StatusSeverity.Good : StatusSeverity.Bad);

            Dictionary<string, object> dg = ReadFirstWmiObject(
                @"root\Microsoft\Windows\DeviceGuard",
                "SELECT * FROM Win32_DeviceGuard");

            AddSecureBoot(snapshot);
            AddVirtualizationInfo(snapshot);
            AddDeviceGuardInfo(snapshot, dg);
            AddRegistryInfo(snapshot);
            AddCapabilities(snapshot);

            return snapshot;
        }

        private static void AddOsInfo(ProtectionSnapshot snapshot)
        {
            Dictionary<string, object> os = ReadFirstWmiObject("root\\CIMV2", "SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            if (os.Count == 0)
            {
                snapshot.Add("Windows", "Неизвестно", "Win32_OperatingSystem недоступен.", StatusSeverity.Unknown);
                return;
            }

            string detail = string.Format(
                CultureInfo.CurrentCulture,
                "{0}; version {1}; build {2}; {3}",
                GetString(os, "Caption"),
                GetString(os, "Version"),
                GetString(os, "BuildNumber"),
                GetString(os, "OSArchitecture"));

            snapshot.Add("Windows", "Обнаружена", detail, StatusSeverity.Info);
        }

        private static void AddSecureBoot(ProtectionSnapshot snapshot)
        {
            string state = RunPowerShellScalar("try { if (Confirm-SecureBootUEFI) { 'Enabled' } else { 'Disabled' } } catch { 'Недоступно: ' + $_.Exception.Message }", 5000);
            if (state.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
            {
                snapshot.Add("Secure Boot", "Включен", "Confirm-SecureBootUEFI вернул True.", StatusSeverity.Good);
            }
            else if (state.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            {
                snapshot.Add("Secure Boot", "Выключен", "Confirm-SecureBootUEFI вернул False.", StatusSeverity.Warning);
            }
            else
            {
                snapshot.Add("Secure Boot", "Неизвестно", state, StatusSeverity.Unknown);
            }
        }

        private static void AddVirtualizationInfo(ProtectionSnapshot snapshot)
        {
            Dictionary<string, object> computer = ReadFirstWmiObject("root\\CIMV2", "SELECT HypervisorPresent FROM Win32_ComputerSystem");
            bool hypervisorPresent = GetBool(computer, "HypervisorPresent");
            snapshot.Add(
                "Гипервизор",
                hypervisorPresent ? "Запущен" : "Не запущен",
                "Win32_ComputerSystem.HypervisorPresent = " + hypervisorPresent,
                hypervisorPresent ? StatusSeverity.Good : StatusSeverity.Info);

            Dictionary<string, object> cpu = ReadFirstWmiObject("root\\CIMV2", "SELECT VMMonitorModeExtensions, VirtualizationFirmwareEnabled, SecondLevelAddressTranslationExtensions FROM Win32_Processor");
            if (cpu.Count == 0)
            {
                snapshot.Add("Виртуализация в прошивке", "Неизвестно", "Win32_Processor недоступен.", StatusSeverity.Unknown);
                return;
            }

            bool vmExtensions = GetBool(cpu, "VMMonitorModeExtensions");
            bool firmware = GetBool(cpu, "VirtualizationFirmwareEnabled");
            bool slat = GetBool(cpu, "SecondLevelAddressTranslationExtensions");
            StatusSeverity severity = vmExtensions && (firmware || hypervisorPresent) && slat ? StatusSeverity.Good : StatusSeverity.Warning;
            string state = severity == StatusSeverity.Good ? "Доступна" : "Проверьте BIOS/UEFI";
            string detail = string.Format(
                CultureInfo.CurrentCulture,
                "Расширения виртуализации={0}; включено в прошивке={1}; SLAT={2}",
                vmExtensions,
                firmware,
                slat);
            snapshot.Add("Виртуализация в прошивке", state, detail, severity);
        }

        private static void AddDeviceGuardInfo(ProtectionSnapshot snapshot, Dictionary<string, object> dg)
        {
            if (dg.Count == 0)
            {
                snapshot.Add("Win32_DeviceGuard", "Недоступен", "WMI-класс root\\Microsoft\\Windows\\DeviceGuard:Win32_DeviceGuard не вернул данных.", StatusSeverity.Unknown);
                return;
            }

            HashSet<int> configured = ToIntSet(GetValue(dg, "SecurityServicesConfigured"));
            HashSet<int> running = ToIntSet(GetValue(dg, "SecurityServicesRunning"));

            int? vbs = GetNullableInt(dg, "VirtualizationBasedSecurityStatus");
            snapshot.Add(
                "Безопасность на основе виртуализации",
                MapVbsStatus(vbs),
                "VirtualizationBasedSecurityStatus=" + FormatNullable(vbs),
                vbs == 2 ? StatusSeverity.Good : (vbs == 1 ? StatusSeverity.Warning : StatusSeverity.Info));

            AddServiceState(snapshot, "Credential Guard", 1, configured, running, ReadDword(@"SYSTEM\CurrentControlSet\Control\Lsa", "LsaCfgFlags"));
            AddServiceState(snapshot, "HVCI / целостность памяти", 2, configured, running, ReadDword(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled"));

            int? ci = GetNullableInt(dg, "CodeIntegrityPolicyEnforcementStatus");
            StatusSeverity ciSeverity = ci == 2 ? StatusSeverity.Good : (ci == 1 ? StatusSeverity.Warning : StatusSeverity.Info);
            snapshot.Add(
                "Политика Config-CI",
                MapCiStatus(ci),
                "CodeIntegrityPolicyEnforcementStatus=" + FormatNullable(ci),
                ciSeverity);
        }

        private static void AddServiceState(
            ProtectionSnapshot snapshot,
            string name,
            int serviceId,
            HashSet<int> configured,
            HashSet<int> running,
            int? registryValue)
        {
            bool isRunning = running.Contains(serviceId);
            bool isConfigured = configured.Contains(serviceId) || (registryValue.HasValue && registryValue.Value != 0);
            string state;
            StatusSeverity severity;

            if (isRunning)
            {
                state = "Включен и работает";
                severity = StatusSeverity.Good;
            }
            else if (isConfigured)
            {
                state = "Настроен, не работает";
                severity = StatusSeverity.Warning;
            }
            else
            {
                state = "Не работает";
                severity = StatusSeverity.Info;
            }

            string detail = string.Format(
                CultureInfo.CurrentCulture,
                "Настроено={0}; работает={1}; реестр={2}",
                configured.Contains(serviceId),
                running.Contains(serviceId),
                FormatNullable(registryValue));
            snapshot.Add(name, state, detail, severity);
        }

        private static void AddRegistryInfo(ProtectionSnapshot snapshot)
        {
            int? vbs = ReadDword(@"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity");
            int? platform = ReadDword(@"SYSTEM\CurrentControlSet\Control\DeviceGuard", "RequirePlatformSecurityFeatures");
            int? locked = ReadDword(@"SYSTEM\CurrentControlSet\Control\DeviceGuard", "Locked");
            string state = vbs == 1 ? "VBS включается" : (vbs == 0 ? "VBS выключается" : "Не задано");
            StatusSeverity severity = vbs == 1 ? StatusSeverity.Good : StatusSeverity.Info;
            snapshot.Add(
                "Реестр DeviceGuard",
                state,
                string.Format(CultureInfo.CurrentCulture, "EnableVBS={0}; RequirePlatform={1}; Locked={2}", FormatNullable(vbs), FormatNullable(platform), FormatNullable(locked)),
                severity);

            int? policyVbs = ReadDword(@"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity");
            int? policyPlatform = ReadDword(@"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "RequirePlatformSecurityFeatures");
            if (policyVbs.HasValue || policyPlatform.HasValue)
            {
                snapshot.Add(
                    "Политика DeviceGuard",
                    "Задана",
                    string.Format(CultureInfo.CurrentCulture, "Политика EnableVBS={0}; RequirePlatform={1}", FormatNullable(policyVbs), FormatNullable(policyPlatform)),
                    StatusSeverity.Warning);
            }
            else
            {
                snapshot.Add("Политика DeviceGuard", "Не задана", "Значения HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\DeviceGuard не найдены.", StatusSeverity.Info);
            }
        }

        private static void AddCapabilities(ProtectionSnapshot snapshot)
        {
            AddCapability(snapshot, "Совместимость DG", "DG_Capable");
            AddCapability(snapshot, "Совместимость CG", "CG_Capable");
            AddCapability(snapshot, "Совместимость HVCI", "HVCI_Capable");
        }

        private static void AddCapability(ProtectionSnapshot snapshot, string title, string valueName)
        {
            int? value = ReadDword(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Capabilities", valueName);
            StatusSeverity severity = StatusSeverity.Unknown;
            if (value == 2)
            {
                severity = StatusSeverity.Good;
            }
            else if (value == 1)
            {
                severity = StatusSeverity.Warning;
            }
            else if (value == 0)
            {
                severity = StatusSeverity.Bad;
            }

            snapshot.Add(title, MapCapability(value), "Capabilities\\" + valueName + "=" + FormatNullable(value), severity);
        }

        private static string MapVbsStatus(int? value)
        {
            if (!value.HasValue)
            {
                return "Неизвестно";
            }

            switch (value.Value)
            {
                case 0:
                    return "Не включена";
                case 1:
                    return "Включена, не работает";
                case 2:
                    return "Включена и работает";
                default:
                    return "Неизвестно (" + value.Value + ")";
            }
        }

        private static string MapCiStatus(int? value)
        {
            if (!value.HasValue)
            {
                return "Неизвестно";
            }

            switch (value.Value)
            {
                case 0:
                    return "Не включена";
                case 1:
                    return "Режим аудита";
                case 2:
                    return "Принудительный режим";
                default:
                    return "Неизвестно (" + value.Value + ")";
            }
        }

        private static string MapCapability(int? value)
        {
            if (!value.HasValue)
            {
                return "Не проверялось";
            }

            switch (value.Value)
            {
                case 0:
                    return "Недоступно";
                case 1:
                    return "Доступно частично";
                case 2:
                    return "Совместимо";
                default:
                    return "Неизвестно (" + value.Value + ")";
            }
        }

        private static Dictionary<string, object> ReadFirstWmiObject(string scopePath, string query)
        {
            Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scopePath, query))
                using (ManagementObjectCollection collection = searcher.Get())
                {
                    foreach (ManagementObject item in collection)
                    {
                        using (item)
                        {
                            foreach (PropertyData property in item.Properties)
                            {
                                values[property.Name] = property.Value;
                            }
                        }

                        break;
                    }
                }
            }
            catch
            {
                values.Clear();
            }

            return values;
        }

        private static object GetValue(Dictionary<string, object> values, string name)
        {
            object value;
            return values.TryGetValue(name, out value) ? value : null;
        }

        private static string GetString(Dictionary<string, object> values, string name)
        {
            object value = GetValue(values, name);
            return value == null ? string.Empty : value.ToString();
        }

        private static bool GetBool(Dictionary<string, object> values, string name)
        {
            object value = GetValue(values, name);
            if (value == null)
            {
                return false;
            }

            try
            {
                return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return false;
            }
        }

        private static int? GetNullableInt(Dictionary<string, object> values, string name)
        {
            object value = GetValue(values, name);
            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        private static HashSet<int> ToIntSet(object value)
        {
            HashSet<int> set = new HashSet<int>();
            if (value == null)
            {
                return set;
            }

            IEnumerable enumerable = value as IEnumerable;
            if (enumerable == null || value is string)
            {
                TryAddInt(set, value);
                return set;
            }

            foreach (object item in enumerable)
            {
                TryAddInt(set, item);
            }

            return set;
        }

        private static void TryAddInt(HashSet<int> set, object value)
        {
            try
            {
                set.Add(Convert.ToInt32(value, CultureInfo.InvariantCulture));
            }
            catch
            {
                // Ignore non-numeric WMI values.
            }
        }

        private static int? ReadDword(string subKey, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(subKey, false))
                {
                    if (key == null)
                    {
                        return null;
                    }

                    object value = key.GetValue(valueName);
                    if (value == null)
                    {
                        return null;
                    }

                    return Convert.ToInt32(value, CultureInfo.InvariantCulture);
                }
            }
            catch
            {
                return null;
            }
        }

        private static string FormatNullable(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "не задано";
        }

        private static string RunPowerShellScalar(string command, int timeoutMilliseconds)
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -Command " + Quote(command),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        return "Недоступно: PowerShell не запустился.";
                    }

                    if (!process.WaitForExit(timeoutMilliseconds))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch
                        {
                        }

                        return "Недоступно: PowerShell не ответил вовремя.";
                    }

                    string output = process.StandardOutput.ReadToEnd().Trim();
                    string error = process.StandardError.ReadToEnd().Trim();
                    return string.IsNullOrWhiteSpace(output) ? error : output;
                }
            }
            catch (Exception ex)
            {
                return "Недоступно: " + ex.Message;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
