using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacChangerApp
{
    internal class AdapterEntry
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string MacAddress { get; set; } = "";
        public string Guid { get; set; } = "";
        public string RegSubKey { get; set; } = "";
        public string InterfaceName { get; set; } = "";
        public bool Connected { get; set; }

        public override string ToString() =>
            string.IsNullOrWhiteSpace(InterfaceName)
                ? $"{Name} — {Description}"
                : $"{InterfaceName} — {Description}";
    }

    internal class MacProfile
    {
        public string Label { get; set; } = "";
        public string MacAddress { get; set; } = "";

        public override string ToString() => $"{Label} ({FormatWithDashes(MacAddress)})";

        public static string FormatWithDashes(string cleanMac)
        {
            if (cleanMac.Length != 12) return cleanMac;
            return string.Join("-", Enumerable.Range(0, 6).Select(i => cleanMac.Substring(i * 2, 2)));
        }
    }

    public class MainForm : Form
    {
        private const string ClassSubKeyRoot =
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        private static readonly string ProfilesFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MacChangerApp",
            "profiles.json");

        private readonly ComboBox _cmbAdapters = new ComboBox();
        private readonly Button _btnRefresh = new Button();

        private readonly Label _lblActiveMac = new Label();
        private readonly Label _lblOverride = new Label();
        private readonly Label _lblRegInfo = new Label();

        private readonly ComboBox _cmbProfiles = new ComboBox();
        private readonly TextBox _txtProfileLabel = new TextBox();
        private readonly Button _btnSaveProfile = new Button();
        private readonly Button _btnDeleteProfile = new Button();

        private readonly TextBox _txtMac = new TextBox();
        private readonly Button _btnRandom = new Button();

        private readonly Button _btnApply = new Button();
        private readonly Button _btnToggle = new Button();
        private readonly Button _btnRevert = new Button();
        private readonly Label _lblStatus = new Label();

        private List<AdapterEntry> _adapters = new List<AdapterEntry>();
        private List<MacProfile> _profiles = new List<MacProfile>();
        private readonly Random _rng = new Random();

        public MainForm()
        {
            Text = "MAC Address Manager";
            ClientSize = new Size(490, 458);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);

            BuildUi();
            EnsureDesktopShortcut();
            LoadProfiles();
            LoadAdapters();
        }

        private void BuildUi()
        {
            // 1. Adapter Row
            var lblAdapter = new Label { Text = "Network Adapter:", Location = new Point(20, 14), AutoSize = true };
            _cmbAdapters.Location = new Point(20, 38);
            _cmbAdapters.Size = new Size(362, 26);
            _cmbAdapters.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbAdapters.SelectedIndexChanged += (_, __) => RefreshSelectedState();

            _btnRefresh.Text = "Refresh";
            _btnRefresh.Location = new Point(390, 37);
            _btnRefresh.Size = new Size(80, 27);
            _btnRefresh.Click += (_, __) =>
            {
                if (LoadAdapters() && !IsDisposed && _adapters.Count > 0)
                    _lblStatus.Text = "Adapter list refreshed.";
            };

            // 2. Status Group
            var grpInfo = new GroupBox
            {
                Text = "Current Adapter State",
                Location = new Point(20, 74),
                Size = new Size(450, 92)
            };

            _lblActiveMac.Location = new Point(14, 22);
            _lblActiveMac.Size = new Size(420, 20);
            _lblActiveMac.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);

            _lblOverride.Location = new Point(14, 44);
            _lblOverride.Size = new Size(420, 20);

            _lblRegInfo.Location = new Point(14, 66);
            _lblRegInfo.Size = new Size(420, 20);
            _lblRegInfo.ForeColor = Color.DimGray;

            grpInfo.Controls.AddRange(new Control[] { _lblActiveMac, _lblOverride, _lblRegInfo });

            // 3. Saved Profiles Group
            var grpProfiles = new GroupBox
            {
                Text = "Saved MAC Profiles",
                Location = new Point(20, 174),
                Size = new Size(450, 94)
            };

            _cmbProfiles.Location = new Point(14, 24);
            _cmbProfiles.Size = new Size(340, 26);
            _cmbProfiles.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbProfiles.SelectedIndexChanged += (_, __) =>
            {
                if (_cmbProfiles.SelectedItem is MacProfile p)
                {
                    _txtMac.Text = p.MacAddress;
                    _txtProfileLabel.Text = p.Label;
                }
            };

            _btnDeleteProfile.Text = "Delete";
            _btnDeleteProfile.Location = new Point(362, 23);
            _btnDeleteProfile.Size = new Size(74, 27);
            _btnDeleteProfile.Click += (_, __) => DeleteSelectedProfile();

            _txtProfileLabel.Location = new Point(14, 58);
            _txtProfileLabel.Size = new Size(250, 25);
            _txtProfileLabel.PlaceholderText = "Profile name (e.g., Work Wi-Fi, Lab)...";

            _btnSaveProfile.Text = "Save Current MAC";
            _btnSaveProfile.Location = new Point(272, 57);
            _btnSaveProfile.Size = new Size(164, 27);
            _btnSaveProfile.Click += (_, __) => SaveCurrentAsProfile();

            grpProfiles.Controls.AddRange(new Control[]
            {
                _cmbProfiles, _btnDeleteProfile, _txtProfileLabel, _btnSaveProfile
            });

            // 4. Target MAC Input
            var lblMac = new Label
            {
                Text = "Target MAC Address (12 hex chars; 2nd char must be 2, 6, A, or E):",
                Location = new Point(20, 278),
                AutoSize = true
            };

            _txtMac.Location = new Point(20, 302);
            _txtMac.Size = new Size(295, 26);
            _txtMac.CharacterCasing = CharacterCasing.Upper;
            _txtMac.PlaceholderText = "e.g., 02A1B2C3D4E5";

            _btnRandom.Text = "Generate Valid";
            _btnRandom.Location = new Point(323, 301);
            _btnRandom.Size = new Size(147, 27);
            _btnRandom.Click += (_, __) => _txtMac.Text = GenerateValidMac();

            // 5. Action Buttons
            _btnApply.Text = "Apply MAC";
            _btnApply.Location = new Point(20, 342);
            _btnApply.Size = new Size(143, 35);
            _btnApply.BackColor = Color.FromArgb(0, 120, 212);
            _btnApply.ForeColor = Color.White;
            _btnApply.FlatStyle = FlatStyle.Flat;
            _btnApply.Click += async (_, __) => await ApplySelectedMacAsync();

            _btnToggle.Text = "Toggle Spoof";
            _btnToggle.Location = new Point(174, 342);
            _btnToggle.Size = new Size(143, 35);
            _btnToggle.Click += async (_, __) => await ToggleSelectedMacAsync();

            _btnRevert.Text = "Revert Original";
            _btnRevert.Location = new Point(327, 342);
            _btnRevert.Size = new Size(143, 35);
            _btnRevert.Click += async (_, __) => await RevertSelectedMacAsync();

            // 6. Status Label
            _lblStatus.Text = "Ready.";
            _lblStatus.Location = new Point(20, 388);
            _lblStatus.Size = new Size(450, 58);
            _lblStatus.ForeColor = Color.DarkSlateGray;

            Controls.AddRange(new Control[]
            {
                lblAdapter, _cmbAdapters, _btnRefresh,
                grpInfo, grpProfiles,
                lblMac, _txtMac, _btnRandom,
                _btnApply, _btnToggle, _btnRevert, _lblStatus
            });
        }

        // --- Desktop Shortcut ---
        private void EnsureDesktopShortcut()
        {
            try
            {
                string exePath = Environment.ProcessPath ?? Application.ExecutablePath;

                // Only make a shortcut to a real published exe, never to a dev build.
                if (string.IsNullOrWhiteSpace(exePath) ||
                    !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(exePath), "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                    exePath.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    exePath.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return;
                }

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrWhiteSpace(desktop) || !Directory.Exists(desktop)) return;

                string linkPath = Path.Combine(desktop, "MacChanger.lnk");

                // Already points at this copy? Nothing to do. If the exe moved, update it.
                if (File.Exists(linkPath) &&
                    string.Equals(ReadShortcutTarget(linkPath), exePath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;

                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(linkPath);
                shortcut.TargetPath = exePath;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? "";
                shortcut.IconLocation = exePath + ",0";
                shortcut.Description = "MAC Address Manager";
                shortcut.Save();

                _lblStatus.Text = "Desktop shortcut created.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = $"Could not create the desktop shortcut: {ex.Message}";
            }
        }

        private static string? ReadShortcutTarget(string linkPath)
        {
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;

                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(linkPath);
                return (string)shortcut.TargetPath;
            }
            catch
            {
                return null;
            }
        }

        // --- Profiles Persistence ---
        private void LoadProfiles()
        {
            try
            {
                if (File.Exists(ProfilesFilePath))
                {
                    string json = File.ReadAllText(ProfilesFilePath);
                    _profiles = JsonSerializer.Deserialize<List<MacProfile>>(json) ?? new List<MacProfile>();
                }
            }
            catch (Exception ex)
            {
                TryBackupCorruptProfiles();
                _profiles = new List<MacProfile>();
                _lblStatus.Text = $"Saved profiles could not be read; a backup was kept. ({ex.Message})";
                RefreshProfilesDropdown();
                return;
            }

            // Drop unusable entries now instead of failing later at Apply time.
            int removed = _profiles.RemoveAll(
                p => string.IsNullOrWhiteSpace(p.Label) || !TryValidateMac(CleanMac(p.MacAddress), out _));
            if (removed > 0)
            {
                _lblStatus.Text = $"Ignored {removed} saved profile(s) with an invalid MAC address.";
            }

            RefreshProfilesDropdown();
        }

        private static void TryBackupCorruptProfiles()
        {
            try
            {
                if (File.Exists(ProfilesFilePath))
                    File.Copy(ProfilesFilePath, ProfilesFilePath + ".corrupt", overwrite: true);
            }
            catch { }
        }

        private void PersistProfiles()
        {
            try
            {
                string? dir = Path.GetDirectoryName(ProfilesFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(_profiles, new JsonSerializerOptions { WriteIndented = true });

                // Write to a temp file first so a crash mid-write cannot truncate the real file.
                string tmp = ProfilesFilePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, ProfilesFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = $"Could not save profiles: {ex.Message}";
            }
        }

        private void RefreshProfilesDropdown(string? selectLabel = null)
        {
            _cmbProfiles.Items.Clear();
            int selectIdx = -1;
            for (int i = 0; i < _profiles.Count; i++)
            {
                _cmbProfiles.Items.Add(_profiles[i]);
                if (selectLabel != null && string.Equals(_profiles[i].Label, selectLabel, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = i;
                }
            }
            if (selectIdx >= 0) _cmbProfiles.SelectedIndex = selectIdx;
            else if (_cmbProfiles.Items.Count > 0) _cmbProfiles.SelectedIndex = 0;
        }

        private void SaveCurrentAsProfile()
        {
            string clean = CleanMac(_txtMac.Text);
            if (!TryValidateMac(clean, out string err))
            {
                MessageBox.Show(err, "Invalid MAC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string label = _txtProfileLabel.Text.Trim();
            if (string.IsNullOrEmpty(label))
            {
                label = $"Profile {_profiles.Count + 1}";
            }

            var existing = _profiles.FirstOrDefault(p => string.Equals(p.Label, label, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.MacAddress = clean;
            }
            else
            {
                _profiles.Add(new MacProfile { Label = label, MacAddress = clean });
            }

            PersistProfiles();
            RefreshProfilesDropdown(label);
            _lblStatus.Text = $"Saved profile '{label}' ({clean}).";
        }

        private void DeleteSelectedProfile()
        {
            if (!(_cmbProfiles.SelectedItem is MacProfile selected)) return;
            _profiles.Remove(selected);
            PersistProfiles();
            RefreshProfilesDropdown();
            _lblStatus.Text = $"Deleted profile '{selected.Label}'.";
        }

        // --- MAC Validation & Registry Helpers ---
        private string GenerateValidMac()
        {
            const string hex = "0123456789ABCDEF";
            char[] secondPool = { '2', '6', 'A', 'E' };
            char[] chars = new char[12];
            chars[0] = hex[_rng.Next(hex.Length)];
            chars[1] = secondPool[_rng.Next(secondPool.Length)];
            for (int i = 2; i < 12; i++) chars[i] = hex[_rng.Next(hex.Length)];
            return new string(chars);
        }

        private static string CleanMac(string raw) =>
            Regex.Replace(raw ?? "", "[^0-9A-Fa-f]", "").ToUpperInvariant();

        private static bool TryValidateMac(string clean, out string error)
        {
            if (clean.Length != 12)
            {
                error = "MAC address must be 12 hexadecimal characters.";
                return false;
            }
            if (clean == "000000000000" || clean == "FFFFFFFFFFFF")
            {
                error = "Zero or broadcast MAC addresses are not allowed.";
                return false;
            }
            char c2 = clean[1];
            if (c2 != '2' && c2 != '6' && c2 != 'A' && c2 != 'E')
            {
                error = "Second hex character must be 2, 6, A, or E for a locally administered unicast MAC.";
                return false;
            }
            error = "";
            return true;
        }

        private static Dictionary<string, string> BuildDriverSubKeyMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var root = Registry.LocalMachine.OpenSubKey(ClassSubKeyRoot);
            if (root == null) return map;

            foreach (string subName in root.GetSubKeyNames())
            {
                if (!Regex.IsMatch(subName, @"^\d{4}$")) continue;
                using var sub = root.OpenSubKey(subName);
                if (sub?.GetValue("NetCfgInstanceId") is string cfgId && !string.IsNullOrWhiteSpace(cfgId))
                {
                    map[cfgId] = subName;
                }
            }
            return map;
        }

        private static bool IsVirtualAdapter(string name, string description, string interfaceName)
        {
            if (interfaceName.StartsWith("Local Area Connection*", StringComparison.OrdinalIgnoreCase))
                return true;

            string combined = $"{name} {description}";
            return combined.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0
                || combined.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string? ReadOverride(string subKey)
        {
            if (string.IsNullOrEmpty(subKey)) return null;
            using var key = Registry.LocalMachine.OpenSubKey($@"{ClassSubKeyRoot}\{subKey}");
            return key?.GetValue("NetworkAddress") as string;
        }

        // Remembers any NetworkAddress value that existed before this app touched an adapter,
        // so "Revert" restores it instead of deleting an override someone else set.
        private static readonly string OriginalsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MacChangerApp",
            "originals.json");

        private static Dictionary<string, string>? _originalsCache;

        private static Dictionary<string, string> Originals
        {
            get
            {
                if (_originalsCache != null) return _originalsCache;

                try
                {
                    var loaded = File.Exists(OriginalsFilePath)
                        ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(OriginalsFilePath))
                        : null;
                    _originalsCache = loaded != null
                        ? new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                catch
                {
                    _originalsCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                return _originalsCache;
            }
        }

        private static void SaveOriginals()
        {
            try
            {
                string? dir = Path.GetDirectoryName(OriginalsFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(Originals, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(OriginalsFilePath, json);
            }
            catch { }
        }

        private void WriteOverride(string subKey, string mac)
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{ClassSubKeyRoot}\{subKey}", writable: true)
                ?? throw new InvalidOperationException($"Registry key {subKey} not found.");

            string? current = key.GetValue("NetworkAddress") as string;
            if (!string.IsNullOrEmpty(current) &&
                !string.Equals(current, mac, StringComparison.OrdinalIgnoreCase) &&
                !Originals.ContainsKey(subKey))
            {
                Originals[subKey] = current;
                SaveOriginals();
            }

            key.SetValue("NetworkAddress", mac, RegistryValueKind.String);
        }

        private static bool HasSavedOriginal(string subKey) =>
            !string.IsNullOrEmpty(subKey) && Originals.TryGetValue(subKey, out string? v) && !string.IsNullOrEmpty(v);

        private void DeleteOverride(string subKey)
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{ClassSubKeyRoot}\{subKey}", writable: true);

            if (Originals.TryGetValue(subKey, out string? original) && !string.IsNullOrEmpty(original))
            {
                key?.SetValue("NetworkAddress", original, RegistryValueKind.String);
                Originals.Remove(subKey);
                SaveOriginals();
                return;
            }

            if (key?.GetValue("NetworkAddress") != null)
            {
                key.DeleteValue("NetworkAddress", throwOnMissingValue: false);
            }

            if (Originals.Remove(subKey)) SaveOriginals();
        }

        private bool LoadAdapters()
        {
            string? selectedInterface = (_cmbAdapters.SelectedItem as AdapterEntry)?.InterfaceName;
            var list = new List<AdapterEntry>();

            try
            {
                var subKeyByGuid = BuildDriverSubKeyMap();
                using var searcher = new ManagementObjectSearcher(
                    "SELECT Name, Description, MACAddress, GUID, NetConnectionID, NetEnabled, NetConnectionStatus " +
                    "FROM Win32_NetworkAdapter WHERE MACAddress IS NOT NULL");

                using var results = searcher.Get();
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        string name = mo["Name"]?.ToString() ?? "";
                        string desc = mo["Description"]?.ToString() ?? "";
                        string mac = mo["MACAddress"]?.ToString() ?? "";
                        string guid = mo["GUID"]?.ToString() ?? "";
                        string interfaceName = mo["NetConnectionID"]?.ToString() ?? "";
                        bool? enabled = mo["NetEnabled"] as bool?;

                        int connectionStatus = 0;
                        object? rawStatus = mo["NetConnectionStatus"];
                        if (rawStatus != null)
                        {
                            try { connectionStatus = Convert.ToInt32(rawStatus); } catch { }
                        }

                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(guid) ||
                            string.IsNullOrWhiteSpace(interfaceName))
                        {
                            continue;
                        }

                        // Only show adapters that are enabled and are not virtual/hidden.
                        if (enabled == false) continue;
                        if (IsVirtualAdapter(name, desc, interfaceName)) continue;

                        if (!subKeyByGuid.TryGetValue(guid, out string? subKey) || string.IsNullOrEmpty(subKey))
                            continue;

                        list.Add(new AdapterEntry
                        {
                            Name = name,
                            Description = desc,
                            MacAddress = mac,
                            Guid = guid,
                            RegSubKey = subKey,
                            InterfaceName = interfaceName,
                            Connected = connectionStatus == 2
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                // Keep the existing list/selection so a transient WMI failure does not clear the UI.
                if (!IsDisposed) _lblStatus.Text = $"Could not enumerate network adapters: {ex.Message}";
                return false;
            }

            _adapters = list.OrderBy(a => a.InterfaceName, StringComparer.OrdinalIgnoreCase).ToList();
            _cmbAdapters.Items.Clear();

            int idxToSelect = -1;
            int firstConnected = -1;

            for (int i = 0; i < _adapters.Count; i++)
            {
                _cmbAdapters.Items.Add(_adapters[i]);
                if (string.Equals(_adapters[i].InterfaceName, selectedInterface, StringComparison.OrdinalIgnoreCase))
                    idxToSelect = i;
                if (firstConnected < 0 && _adapters[i].Connected)
                    firstConnected = i;
            }

            if (_cmbAdapters.Items.Count > 0)
            {
                if (idxToSelect < 0) idxToSelect = firstConnected >= 0 ? firstConnected : 0;
                _cmbAdapters.SelectedIndex = idxToSelect;
            }
            else if (!IsDisposed)
            {
                _lblStatus.Text = "No enabled physical network adapters were found.";
            }

            return true;
        }

        private void RefreshSelectedState()
        {
            if (IsDisposed || !(_cmbAdapters.SelectedItem is AdapterEntry entry)) return;

            try
            {
                string? liveMac = ReadLiveMac(entry.Guid);
                if (!string.IsNullOrWhiteSpace(liveMac)) entry.MacAddress = liveMac;
            }
            catch { }

            string? ov = ReadOverride(entry.RegSubKey);
            _lblActiveMac.Text = $"Active MAC: {entry.MacAddress}";
            _lblRegInfo.Text = $"Interface: {entry.InterfaceName} | Class Key: {entry.RegSubKey} | GUID: {entry.Guid}";

            if (!string.IsNullOrEmpty(ov))
            {
                _lblOverride.Text = $"Spoof Override: ON ({ov})";
                _lblOverride.ForeColor = Color.DarkGreen;
                _btnToggle.Text = "Toggle: Turn OFF";
            }
            else
            {
                _lblOverride.Text = "Spoof Override: OFF (Hardware MAC)";
                _lblOverride.ForeColor = Color.DimGray;
                _btnToggle.Text = "Toggle: Turn ON";
            }
        }

        private static string? ReadLiveMac(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid)) return null;
            string safeGuid = guid.Replace("'", "''");

            using var searcher = new ManagementObjectSearcher(
                $"SELECT MACAddress FROM Win32_NetworkAdapter WHERE GUID = '{safeGuid}'");
            using var results = searcher.Get();

            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    string? mac = mo["MACAddress"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(mac)) return mac;
                }
            }
            return null;
        }

        private static async Task<(bool Verified, string? LastMac)> WaitForLiveMacAsync(
            string guid, Func<string, bool> predicateOnCleanMac, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            string? lastMac = null;

            while (DateTime.UtcNow < deadline)
            {
                lastMac = await Task.Run(() => ReadLiveMac(guid));
                if (lastMac != null && predicateOnCleanMac(CleanMac(lastMac)))
                {
                    return (true, lastMac);
                }
                await Task.Delay(700);
            }

            return (false, lastMac);
        }

        private static async Task RestartAdapterAsync(string interfaceName)
        {
            if (string.IsNullOrWhiteSpace(interfaceName))
                throw new InvalidOperationException("This adapter has no connection name (NetConnectionID).");

            await Task.Run(() =>
            {
                var psi = new ProcessStartInfo("powershell.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    // The adapter name is passed through an environment variable so it is never
                    // parsed as part of the elevated PowerShell command text.
                    Arguments = "-NoProfile -NonInteractive -Command \"$a = Get-NetAdapter | Where-Object { $_.Name -eq $env:MACCHANGER_ADAPTER }; if (-not $a) { throw ('Adapter not found: ' + $env:MACCHANGER_ADAPTER) }; Restart-NetAdapter -InputObject $a -Confirm:$false -ErrorAction Stop\""
                };
                psi.Environment["MACCHANGER_ADAPTER"] = interfaceName;

                using var proc = Process.Start(psi)
                    ?? throw new InvalidOperationException("Could not start PowerShell.");

                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();

                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException($"Restarting '{interfaceName}' timed out after 30 seconds.");
                }

                string stdout = stdoutTask.GetAwaiter().GetResult();
                string stderr = stderrTask.GetAwaiter().GetResult();

                if (proc.ExitCode != 0)
                {
                    string detail = (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim();
                    throw new InvalidOperationException(
                        $"Restart-NetAdapter failed with exit code {proc.ExitCode}" +
                        (string.IsNullOrEmpty(detail) ? "." : $": {detail}"));
                }
            });
        }

        private void SetBusy(bool busy, string status)
        {
            _btnApply.Enabled = !busy;
            _btnToggle.Enabled = !busy;
            _btnRevert.Enabled = !busy;
            _btnRefresh.Enabled = !busy;
            _cmbAdapters.Enabled = !busy;
            _lblStatus.Text = status;
        }

        private async Task ApplySelectedMacAsync()
        {
            if (!(_cmbAdapters.SelectedItem is AdapterEntry entry)) return;
            string clean = CleanMac(_txtMac.Text);
            if (!TryValidateMac(clean, out string err))
            {
                MessageBox.Show(err, "Invalid MAC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool wroteOverride = false;
            try
            {
                SetBusy(true, $"Applying {clean} to {entry.InterfaceName} and restarting adapter...");
                WriteOverride(entry.RegSubKey, clean);
                wroteOverride = true;
                await RestartAdapterAsync(entry.InterfaceName);

                var (verified, lastMac) = await WaitForLiveMacAsync(
                    entry.Guid, mac => mac == clean, TimeSpan.FromSeconds(15));

                if (!IsDisposed) RefreshSelectedState();
                if (verified)
                {
                    _lblStatus.Text = $"Applied {clean} to {entry.InterfaceName}.";
                }
                else
                {
                    _lblStatus.Text =
                        $"Override saved, but {entry.InterfaceName} still reports {lastMac ?? "an unknown MAC"} " +
                        "after the restart. The driver may ignore NetworkAddress; a reboot may be required.";
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _lblStatus.Text = wroteOverride
                        ? $"Error: {ex.Message} The registry override was written; press Revert Original or reboot to undo it."
                        : $"Error: {ex.Message}";
                }
            }
            finally
            {
                if (!IsDisposed) SetBusy(false, _lblStatus.Text);
            }
        }

        private async Task ToggleSelectedMacAsync()
        {
            if (!(_cmbAdapters.SelectedItem is AdapterEntry entry)) return;
            string? currentOverride = ReadOverride(entry.RegSubKey);

            if (!string.IsNullOrEmpty(currentOverride))
                await RevertSelectedMacAsync();
            else
                await ApplySelectedMacAsync();
        }

        private async Task RevertSelectedMacAsync()
        {
            if (!(_cmbAdapters.SelectedItem is AdapterEntry entry)) return;

            string? previous = ReadOverride(entry.RegSubKey);
            if (string.IsNullOrEmpty(previous))
            {
                _lblStatus.Text = "No spoof override is set; nothing to revert.";
                return;
            }

            try
            {
                bool restoringOriginal = HasSavedOriginal(entry.RegSubKey);
                string target = restoringOriginal ? "the previous override" : "burned-in MAC";

                SetBusy(true, $"Reverting {entry.InterfaceName} to {target}...");
                DeleteOverride(entry.RegSubKey);
                await RestartAdapterAsync(entry.InterfaceName);

                var (verified, lastMac) = await WaitForLiveMacAsync(
                    entry.Guid, mac => mac != CleanMac(previous), TimeSpan.FromSeconds(15));

                if (!IsDisposed) RefreshSelectedState();
                if (verified)
                {
                    _lblStatus.Text = restoringOriginal
                        ? $"Restored the previous NetworkAddress override on {entry.InterfaceName}."
                        : $"Reverted {entry.InterfaceName} to burned-in hardware MAC.";
                }
                else
                {
                    _lblStatus.Text =
                        $"Override removed, but {entry.InterfaceName} still reports {lastMac ?? "the spoofed MAC"}; " +
                        "a reboot may be required.";
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _lblStatus.Text = $"Error: {ex.Message}";
            }
            finally
            {
                if (!IsDisposed) SetBusy(false, _lblStatus.Text);
            }
        }

        [STAThread]
        public static void Main()
        {
            if (!IsElevated())
            {
                if (!TryRelaunchElevated())
                {
                    MessageBox.Show(
                        "MAC Address Manager needs administrator rights to change adapter settings.\r\n\r\n" +
                        "Run it again and approve the elevation prompt.",
                        "Administrator rights required",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        private static bool IsElevated()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryRelaunchElevated()
        {
            try
            {
                string? processPath = Environment.ProcessPath;

                string fileName;
                string arguments = "";

                // When started as `dotnet MacChanger.dll`, ProcessPath is dotnet.exe and the
                // real entry point has to be passed as an argument. Environment.GetCommandLineArgs()[0]
                // is the managed entry path (the .dll in that case), and works in single-file builds
                // where Assembly.Location is empty.
                if (!string.IsNullOrEmpty(processPath) &&
                    string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string entryPath = Environment.GetCommandLineArgs().FirstOrDefault() ?? "";
                    if (string.IsNullOrEmpty(entryPath))
                        return false;

                    fileName = processPath;
                    arguments = "\"" + entryPath + "\"";
                }
                else
                {
                    fileName = !string.IsNullOrEmpty(processPath) ? processPath : Application.ExecutablePath;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppContext.BaseDirectory
                };

                Process.Start(psi);
                return true;
            }
            catch
            {
                // Most commonly ERROR_CANCELLED: the user declined the UAC prompt.
                return false;
            }
        }
    }
}