using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("CivSwitchFS-kaiHEN Safe Edition")]
[assembly: AssemblyDescription("One-click ESP32 / S2 / S3 flasher for the CivSwitchFS-kaiHEN offline bridge with the automatic installer")]
[assembly: AssemblyProduct("CivSwitchFS-kaiHEN Safe Edition")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyVersion("1.7.0.0")]
[assembly: AssemblyFileVersion("1.7.0.0")]

namespace Switch2SafeFlasher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--auto")
            {
                return AutoMode();
            }

            if (args.Length > 0 && args[0] == "--selftest")
            {
                return SelfTest();
            }

            if (args.Length > 0 && args[0] == "--check")
            {
                return CheckMode();
            }

            if (args.Length > 1 && args[0] == "--sd-copy")
            {
                return SdCopyMode(args[1]);
            }

            if (args.Length > 0 && args[0] == "--sd-fetch")
            {
                return SdFetchMode();
            }

            if (args.Length > 0 && args[0] == "--sources")
            {
                return SourcesMode();
            }

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "crash.log"), e.ExceptionObject.ToString()); } catch { }
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "crash.log"), e.Exception.ToString()); } catch { }
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static int SdFetchMode()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string source = SdInstaller.EnsureSource(exeDir,
                    delegate(string line) { log.AppendLine(line); }, null);
                log.AppendLine("source=" + source);
                log.AppendLine("files=" + Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length);
                File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sd-fetch.log"), log.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR " + ex.ToString());
                try
                {
                    File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sd-fetch.log"), log.ToString());
                }
                catch
                {
                }
                return 1;
            }
        }

        private static int SourcesMode()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                FirmwareSources.Ensure(exeDir);
                log.AppendLine("exeDir=" + exeDir);
                log.AppendLine("bridge=" + Path.Combine(exeDir, "source", "CivSwitch-SerialBridge", "esp32-bridge"));
                log.AppendLine("ino=" + File.Exists(Path.Combine(exeDir, "source", "CivSwitch-SerialBridge", "esp32-bridge", "esp32-bridge.ino")));
                log.AppendLine("gen=" + File.Exists(Path.Combine(exeDir, "source", "CivSwitch-SerialBridge", "esp32-bridge", "tools", "gen_payloads.py")));
                File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sources.log"), log.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR " + ex.Message);
                try
                {
                    File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sources.log"), log.ToString());
                }
                catch
                {
                }
                return 1;
            }
        }

        private static int SdCopyMode(string destination)
        {
            StringBuilder log = new StringBuilder();
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string source = SdInstaller.SourceDirectory(exeDir);
                if (source == null)
                {
                    throw new InvalidOperationException("SD source folder not found.");
                }
                long needed = SdInstaller.NeededBytes(SdInstaller.LoadManifest(source));
                log.AppendLine("source=" + source);
                log.AppendLine("destination=" + destination);
                log.AppendLine("needed=" + needed);
                Directory.CreateDirectory(destination);

                int lastTick = -1;
                SdInstaller.Copy(source, destination, delegate(int pct, string rel)
                {
                    int tick = pct / 10;
                    if (tick != lastTick)
                    {
                        lastTick = tick;
                        log.AppendLine(pct + "% " + rel);
                    }
                });
                log.AppendLine("OK");
                File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sd.log"), log.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR " + ex.Message);
                try
                {
                    File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "sd.log"), log.ToString());
                }
                catch
                {
                }
                return 1;
            }
        }

        private static int CheckMode()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string json;
                using (WebClient client = new WebClient())
                {
                    client.Headers["User-Agent"] = "switch2-safe-flasher";
                    client.Encoding = Encoding.UTF8;
                    json = client.DownloadString(
                        "https://api.github.com/repos/s8n/CivSwitchFS-kaiHEN/commits/slop");
                }
                Match sha = Regex.Match(json, "\"sha\"\\s*:\\s*\"([0-9a-f]{40})\"");
                string head = sha.Success ? sha.Groups[1].Value : "";
                string local = Flasher.UpstreamSha();
                log.AppendLine("head=" + head);
                log.AppendLine("local=" + local);
                log.AppendLine("upToDate=" +
                    string.Equals(head, local, StringComparison.OrdinalIgnoreCase));
                File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "check.log"), log.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR " + ex.Message);
                try
                {
                    File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "check.log"), log.ToString());
                }
                catch
                {
                }
                return 1;
            }
        }

        private static int SelfTest()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                Tools tools = Flasher.EnsureTools();
                log.AppendLine("dir=" + tools.Directory);
                log.AppendLine("label=" + tools.FirmwareLabel);
                log.AppendLine("s3=" + tools.FirmwareS3);
                log.AppendLine("s2=" + tools.FirmwareS2);
                log.AppendLine("esp32=" + tools.FirmwareEsp32);
                log.AppendLine("seedS3=" + tools.SeedS3);
                log.AppendLine("seedS2=" + tools.SeedS2);
                log.AppendLine("seedEsp32=" + tools.SeedEsp32);
                log.AppendLine("esptool=" + tools.Esptool);
                log.AppendLine("updateDir=" + Flasher.UpdateDirectory());
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                log.AppendLine("exeDir=" + exeDir);
                log.AppendLine("updater=" + (MainForm.FindUpdaterForTest(exeDir) ?? "none"));
                File.WriteAllText(Path.Combine(tools.Directory, "selftest.log"), log.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("ERROR " + ex);
                try
                {
                    File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "selftest.log"), log.ToString());
                }
                catch
                {
                }
                return 1;
            }
        }

        private static int AutoMode()
        {
            StringBuilder log = new StringBuilder();
            try
            {
                log.AppendLine("CivSwitchFS-kaiHEN Safe Edition Flasher auto mode");
                log.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                Tools tools = Flasher.EnsureTools();
                log.AppendLine("tools=" + tools.Directory);

                BoardInfo board = Flasher.FindBoard(delegate(string s) { log.AppendLine(s); });
                if (board == null)
                {
                    log.AppendLine("NO_BOARD");
                    WriteAutoLog(log);
                    return 2;
                }

                log.AppendLine("board=" + board.Port + " " + board.Mac);
                bool ok = Flasher.Flash(
                    board,
                    delegate(int p) { },
                    delegate(string s) { log.AppendLine(s); },
                    delegate(string s) { log.AppendLine("[stage] " + s); });

                log.AppendLine("RESULT=" + (ok ? "OK" : "FAIL"));
                WriteAutoLog(log);
                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                log.AppendLine("EXCEPTION=" + ex);
                try { Console.Error.WriteLine(ex.ToString()); } catch { }
                WriteAutoLog(log);
                return 3;
            }
        }

        private static void WriteAutoLog(StringBuilder log)
        {
            try
            {
                File.WriteAllText(Path.Combine(Flasher.AppDirectory(), "auto.log"), log.ToString(), Encoding.UTF8);
            }
            catch
            {
                try
                {
                    File.WriteAllText(
                        Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "auto.log"),
                        log.ToString(),
                        Encoding.UTF8);
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class Tools
    {
        public string Directory;
        public string Esptool;
        public string FirmwareS3;
        public string FirmwareS2;
        public string SeedS3;
        public string SeedS2;
        public string SeedEsp32;
        public string FirmwareEsp32;
        public string FirmwareLabel;
    }

    internal sealed class BoardInfo
    {
        public string Port;
        public string Chip;
        public string Mac;
    }

    internal sealed class ProgressState
    {
        public int Last = -1;
        public string Stage = "";
    }

    internal static class Flasher
    {
        private const string FirmwareS3Sha256 = "B1C9E23C5030A4C1C747877979DD517F17D20A28B9F6D14C17CF592DF5708ACF";
        private const string FirmwareS2Sha256 = "9406F97FCA1268822A3AADC188E9DEDC82A25F659E328D7AD52A4B02226E4D47";
        private const string FirmwareEsp32Sha256 = "83F030059B08D36B812DE77329CEE22426A7FBE16B4B5A42EDEDA0A7494CD967";
        private const string SeedS3Sha256 = "BD780869D2B86DE23829EA1FD6AB6657238270FA3728C7093A7CAB6379F7C117";
        private const string SeedS2Sha256 = "C25F8C303841EC8C5733E46C8FEB50DB9961D89BDDF278B1CCC6E6454AE2F6F2";
        private const string SeedEsp32Sha256 = "EC089E10EC882C046827CA9B5034EA8FE2FEE3BBB654A1C1E7BABE2F53C13BB2";
        public static bool UseSeed;
        private static readonly object ToolLock = new object();
        private static readonly object DirLock = new object();
        private static Tools _tools;
        private static string _appDir;
        private static readonly Regex PctRegex = new Regex(@"([0-9]{1,3})\.[0-9]%", RegexOptions.Compiled);

        public static string AppDirectory()
        {
            lock (DirLock)
            {
                if (_appDir != null)
                {
                    return _appDir;
                }

                string exeDir = "";
                try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }

                string[] candidates = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWITCH2Flasher"),
                    string.IsNullOrEmpty(exeDir) ? "" : Path.Combine(exeDir, "SWITCH2Flasher-data"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "SWITCH2Flasher"),
                    Path.Combine(Path.GetTempPath(), "SWITCH2Flasher"),
                    string.IsNullOrEmpty(exeDir) ? "" : Path.Combine(exeDir, "data")
                };

                Exception last = null;
                for (int i = 0; i < candidates.Length; i++)
                {
                    string candidate = candidates[i];
                    if (string.IsNullOrEmpty(candidate))
                    {
                        continue;
                    }

                    try
                    {
                        Directory.CreateDirectory(candidate);
                        string probe = Path.Combine(candidate, ".write-test-" + Guid.NewGuid().ToString("N"));
                        File.WriteAllText(probe, "ok");
                        File.Delete(probe);
                        _appDir = candidate;
                        return candidate;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                    }
                }

                throw new IOException(
                    "No writable data folder was available." +
                    (last != null ? " Last error: " + last.Message : ""),
                    last);
            }
        }

        public static Tools EnsureTools()
        {
            lock (ToolLock)
            {
                if (_tools != null)
                {
                    return _tools;
                }

                Tools tools = new Tools();
                tools.Directory = AppDirectory();
                tools.FirmwareS3 = ExtractGzip(
                    "firmware-s3.bin.gz",
                    "firmware-s3-B1C9E23C.bin",
                    FirmwareS3Sha256);
                tools.FirmwareS2 = ExtractGzip(
                    "firmware-s2.bin.gz",
                    "firmware-s2-9406F97F.bin",
                    FirmwareS2Sha256);
                tools.FirmwareEsp32 = ExtractGzip(
                    "firmware-esp32.bin.gz",
                    "firmware-esp32-83F03005.bin",
                    FirmwareEsp32Sha256);
                tools.Esptool = ExtractRaw(
                    "esptool.exe",
                    "esptool-5.6.0.exe");
                OverrideWithUpstreamBuild(tools);
                _tools = tools;
                return tools;
            }
        }

        // Commit the embedded images were built from.
        public const string BuiltInUpstreamSha = "c493222ec9b7cb7f8b02980140ad68b52ece6ecc";
        public const string BuiltInUpstreamShort = "c493222";

        public static string UpstreamSha()
        {
            string manifest = Path.Combine(UpdateDirectory(), "manifest.json");
            string sha = File.Exists(manifest) ? ManifestValue(manifest, "upstreamSha") : null;
            return string.IsNullOrEmpty(sha) ? BuiltInUpstreamSha : sha;
        }

        public static string UpstreamShort()
        {
            string sha = UpstreamSha();
            return sha.Length >= 7 ? sha.Substring(0, 7) : sha;
        }

        public static string UpdateDirectory()
        {
            lock (DirLock)
            {
                if (_updateDir != null)
                {
                    return _updateDir;
                }

                string exeDir = "";
                try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
                if (!string.IsNullOrEmpty(exeDir))
                {
                    string portable = Path.Combine(exeDir, "fw");
                    try
                    {
                        Directory.CreateDirectory(portable);
                        string probe = Path.Combine(portable, ".write-test-" + Guid.NewGuid().ToString("N"));
                        File.WriteAllText(probe, "ok");
                        File.Delete(probe);
                        _updateDir = portable;
                        return portable;
                    }
                    catch
                    {
                    }
                }

                _updateDir = Path.Combine(AppDirectory(), "fw");
                return _updateDir;
            }
        }

        private static string _updateDir;

        public static void ResetTools()
        {
            lock (ToolLock)
            {
                _tools = null;
            }
        }

        private static string ManifestValue(string path, string key)
        {
            try
            {
                string text = File.ReadAllText(path);
                Match match = Regex.Match(
                    text,
                    "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]*)\"");
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }
            catch
            {
            }
            return null;
        }

        // A build produced by update_firmware.ps1 wins over the embedded image
        // when its manifest hash matches the bytes on disk.
        private static void OverrideWithUpstreamBuild(Tools tools)
        {
            try
            {
                string dir = UpdateDirectory();
                string manifest = Path.Combine(dir, "manifest.json");
                string s3 = Path.Combine(dir, "firmware-s3.bin");
                string esp = Path.Combine(dir, "firmware-esp32.bin");
                if (!File.Exists(manifest) || !File.Exists(s3) || !File.Exists(esp))
                {
                    return;
                }
                if (new FileInfo(s3).Length != 16777216L ||
                    new FileInfo(esp).Length != 4194304L)
                {
                    return;
                }
                string s3Hash = ManifestValue(manifest, "s3Sha256");
                string espHash = ManifestValue(manifest, "esp32Sha256");
                if (s3Hash == null || espHash == null)
                {
                    return;
                }
                if (!string.Equals(Sha256(s3), s3Hash, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Sha256(esp), espHash, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string shortSha = ManifestValue(manifest, "upstreamShort");
                string payload = ManifestValue(manifest, "payloadVersion");
                tools.FirmwareS3 = s3;
                tools.FirmwareEsp32 = esp;

                string s2 = Path.Combine(dir, "firmware-s2.bin");
                string s2Hash = ManifestValue(manifest, "s2Sha256");
                if (File.Exists(s2) && s2Hash != null &&
                    new FileInfo(s2).Length == 4194304L &&
                    string.Equals(Sha256(s2), s2Hash, StringComparison.OrdinalIgnoreCase))
                {
                    tools.FirmwareS2 = s2;
                }

                tools.FirmwareLabel = "s8n " + (shortSha == null ? "?" : shortSha) +
                    (payload == null ? "" : " / " + payload);
            }
            catch
            {
            }
        }

        private static string ExtractGzip(string resourceName, string fileName, string expectedHash)
        {
            string dir = AppDirectory();
            string path = Path.Combine(dir, fileName);

            if (File.Exists(path))
            {
                try
                {
                    if (string.Equals(Sha256(path), expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        return path;
                    }
                }
                catch
                {
                }

                try
                {
                    File.Delete(path);
                }
                catch
                {
                }
            }

            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (resource == null)
                {
                    throw new InvalidOperationException("Embedded resource missing: " + resourceName);
                }

                using (GZipStream gzip = new GZipStream(resource, CompressionMode.Decompress))
                using (FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    gzip.CopyTo(file);
                }
            }

            string actual = Sha256(path);
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Embedded firmware checksum mismatch.");
            }
            return path;
        }

        private static string ExtractRaw(string resourceName, string fileName)
        {
            string dir = AppDirectory();
            string path = Path.Combine(dir, fileName);

            if (File.Exists(path) && new FileInfo(path).Length > 1000000)
            {
                return path;
            }

            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (resource == null)
                {
                    throw new InvalidOperationException("Embedded resource missing: " + resourceName);
                }

                using (FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    resource.CopyTo(file);
                }
            }
            return path;
        }

        private static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(file);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("X2"));
                }
                return sb.ToString();
            }
        }

        private static void ConfigureProcess(ProcessStartInfo info)
        {
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.WorkingDirectory = AppDirectory();
            info.EnvironmentVariables["TEMP"] = AppDirectory();
            info.EnvironmentVariables["TMP"] = AppDirectory();
        }

        public static BoardInfo FindBoard(Action<string> log)
        {
            Tools tools = EnsureTools();
            List<string> ports = CandidatePorts();
            if (ports.Count == 0)
            {
                if (log != null) log("No serial ports found.");
                return null;
            }

            foreach (string port in ports)
            {
                if (log != null) log("Probing " + port + "...");
                string output = ProbePort(tools, port);
                string chip = DetectChip(output);
                if (chip != null)
                {
                    string mac = "";
                    Match m = Regex.Match(output, @"MAC:\s+([0-9A-Fa-f:]{17})");
                    if (m.Success) mac = m.Groups[1].Value;
                    if (log != null) log("Found " + chip + " on " + port + (mac.Length > 0 ? " (" + mac + ")" : ""));
                    BoardInfo board = new BoardInfo();
                    board.Port = port;
                    board.Chip = chip;
                    board.Mac = mac;
                    return board;
                }
                if (output.IndexOf("ESP32", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (log != null) log("Found an unsupported ESP32 variant on " + port + "; skipping.");
                }
            }

            if (log != null) log("No supported ESP32 found.");
            return null;
        }

        private static string DetectChip(string output)
        {
            Match typeMatch = Regex.Match(output, @"Chip type:\s+([^\r\n]+)");
            string type = typeMatch.Success ? typeMatch.Groups[1].Value.Trim() : "";

            if (type.StartsWith("ESP32-S3", StringComparison.OrdinalIgnoreCase))
            {
                return "ESP32-S3";
            }
            if (type.StartsWith("ESP32-S2", StringComparison.OrdinalIgnoreCase))
            {
                return "ESP32-S2";
            }
            if (type.Equals("ESP32", StringComparison.OrdinalIgnoreCase) ||
                type.StartsWith("ESP32-D0WD", StringComparison.OrdinalIgnoreCase))
            {
                return "ESP32-WROOM-32E";
            }

            if (output.IndexOf("ESP32-S3", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "ESP32-S3";
            }
            if (output.IndexOf("ESP32-S2", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "ESP32-S2";
            }
            if (output.IndexOf("ESP32-D0WD", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "ESP32-WROOM-32E";
            }
            return null;
        }

        private static string ProbePort(Tools tools, string port)
        {
            ProcessStartInfo info = new ProcessStartInfo(
                tools.Esptool,
                "--port " + port + " --baud 115200 --before default-reset --after hard-reset chip-id");
            ConfigureProcess(info);

            using (Process process = new Process())
            {
                process.StartInfo = info;
                process.Start();
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(8000))
                {
                    try { process.Kill(); } catch { }
                    try { process.WaitForExit(2000); } catch { }
                }

                string output = "";
                try { output = stdout.Result; } catch { }
                try { output += "\n" + stderr.Result; } catch { }
                return output;
            }
        }

        private static List<string> CandidatePorts()
        {
            List<PortCandidate> scored = new List<PortCandidate>();

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT Name, DeviceID FROM Win32_PnPEntity"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = Convert.ToString(obj["Name"]);
                        string id = Convert.ToString(obj["DeviceID"]);
                        Match m = Regex.Match(name ?? "", @"\((COM\d+)\)");
                        if (!m.Success)
                        {
                            continue;
                        }

                        string combined = ((name ?? "") + " " + (id ?? "")).ToUpperInvariant();
                        if (combined.Contains("BTHENUM") || combined.Contains("BLUETOOTH"))
                        {
                            continue;
                        }

                        int score = 9;
                        if (combined.Contains("CH343")) score = 0;
                        else if (combined.Contains("VID_303A")) score = 1;
                        else if (combined.Contains("CP210")) score = 2;
                        else if (combined.Contains("CH340")) score = 3;
                        else if (combined.Contains("FTDI") || combined.Contains("USB SERIAL")) score = 4;

                        scored.Add(new PortCandidate(m.Groups[1].Value, score));
                    }
                }
            }
            catch
            {
            }

            if (scored.Count == 0)
            {
                string[] ports = System.IO.Ports.SerialPort.GetPortNames();
                for (int i = 0; i < ports.Length; i++)
                {
                    scored.Add(new PortCandidate(ports[i], 8));
                }
            }

            scored.Sort(delegate(PortCandidate a, PortCandidate b)
            {
                int c = a.Score.CompareTo(b.Score);
                if (c != 0) return c;
                return a.Port.CompareTo(b.Port);
            });

            List<string> result = new List<string>();
            for (int i = 0; i < scored.Count; i++)
            {
                if (!result.Contains(scored[i].Port))
                {
                    result.Add(scored[i].Port);
                }
            }
            return result;
        }

        public static bool Flash(
            BoardInfo board,
            Action<int> progress,
            Action<string> log,
            Action<string> stage)
        {
            Tools tools = EnsureTools();
            bool isS3 = board.Chip.StartsWith("ESP32-S3", StringComparison.OrdinalIgnoreCase);
            bool isS2 = board.Chip.StartsWith("ESP32-S2", StringComparison.OrdinalIgnoreCase);
            bool seed = UseSeed;
            string firmware = seed
                ? (isS3 ? tools.SeedS3 : isS2 ? tools.SeedS2 : tools.SeedEsp32)
                : (isS3 ? tools.FirmwareS3 : isS2 ? tools.FirmwareS2 : tools.FirmwareEsp32);
            if (string.IsNullOrEmpty(firmware))
            {
                throw new InvalidOperationException(
                    "No firmware image for " + board.Chip + ".");
            }
            if (log != null)
            {
                log("Port: " + board.Port);
                log("Target: " + board.Chip);
                log("Firmware: " + (seed ? "SeedSow" : "CivSwitchFS-kaiHEN") + " (" + tools.FirmwareLabel + ", " +
                    (isS3 ? "16 MB" : "4 MB") + ")");
            }

            string args = "--port " + board.Port +
                " --baud 460800 --before default-reset --after hard-reset write-flash 0x0 \"" +
                firmware + "\"";

            ProcessStartInfo info = new ProcessStartInfo(tools.Esptool, args);
            ConfigureProcess(info);

            using (Process process = new Process())
            {
                process.StartInfo = info;
                process.Start();

                ProgressState state = new ProgressState();
                object gate = new object();
                StringBuilder lineBuffer = new StringBuilder();

                Thread stdoutThread = new Thread(delegate()
                {
                    char[] buffer = new char[1024];
                    try
                    {
                        int n;
                        while ((n = process.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            string chunk = new string(buffer, 0, n);
                            lock (gate)
                            {
                                for (int i = 0; i < chunk.Length; i++)
                                {
                                    char c = chunk[i];
                                    if (c == '\r' || c == '\n')
                                    {
                                        string line = lineBuffer.ToString().Trim();
                                        lineBuffer.Length = 0;
                                        if (line.Length > 0)
                                        {
                                            HandleLine(line, progress, log, stage, state);
                                        }
                                    }
                                    else if (c != '\b')
                                    {
                                        lineBuffer.Append(c);
                                    }
                                }
                            }
                        }

                        lock (gate)
                        {
                            string last = lineBuffer.ToString().Trim();
                            if (last.Length > 0)
                            {
                                HandleLine(last, progress, log, stage, state);
                            }
                        }
                    }
                    catch
                    {
                    }
                });
                stdoutThread.IsBackground = true;

                Thread stderrThread = new Thread(delegate()
                {
                    try
                    {
                        string line;
                        while ((line = process.StandardError.ReadLine()) != null)
                        {
                            line = line.Trim();
                            if (line.Length > 0 && log != null)
                            {
                                log(line);
                            }
                        }
                    }
                    catch
                    {
                    }
                });
                stderrThread.IsBackground = true;

                stdoutThread.Start();
                stderrThread.Start();

                bool exited = process.WaitForExit(360000);
                if (!exited)
                {
                    try { process.Kill(); } catch { }
                    if (log != null) log("Timed out waiting for the flasher.");
                }

                try { stdoutThread.Join(2000); } catch { }
                try { stderrThread.Join(2000); } catch { }

                if (!exited)
                {
                    return false;
                }

                if (log != null)
                {
                    log("esptool exit code: " + process.ExitCode);
                }
                return process.ExitCode == 0;
            }
        }

        private static void HandleLine(
            string line,
            Action<int> progress,
            Action<string> log,
            Action<string> stage,
            ProgressState state)
        {
            if (line.IndexOf("Writing at", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Match m = PctRegex.Match(line);
                if (m.Success)
                {
                    int pct;
                    if (int.TryParse(m.Groups[1].Value, out pct))
                    {
                        if (pct < 0) pct = 0;
                        if (pct > 100) pct = 100;
                        if (pct != state.Last)
                        {
                            state.Last = pct;
                            if (progress != null) progress(pct);
                        }
                    }
                }
                SetStage("Writing firmware...", stage, state);
                return;
            }

            if (line.IndexOf("Connecting", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetStage("Connecting to board...", stage, state);
                if (log != null) log(line);
                return;
            }

            if (line.IndexOf("Erasing", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetStage("Erasing flash...", stage, state);
                if (log != null) log(line);
                return;
            }

            if (line.IndexOf("Verifying", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetStage("Verifying flash...", stage, state);
                if (log != null) log(line);
                return;
            }

            if (line.IndexOf("Hard resetting", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("hard-reset", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetStage("Restarting board...", stage, state);
                if (log != null) log(line);
                return;
            }

            if (line.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("fatal error", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (log != null) log(line);
                return;
            }

            if (log != null) log(line);
        }

        private static void SetStage(string value, Action<string> stage, ProgressState state)
        {
            if (state.Stage != value)
            {
                state.Stage = value;
                if (stage != null) stage(value);
            }
        }

        private sealed class PortCandidate
        {
            public string Port;
            public int Score;

            public PortCandidate(string port, int score)
            {
                Port = port;
                Score = score;
            }
        }
    }

    internal sealed class SdEntry
    {
        public string Hash;
        public long Size;
        public string Relative;
    }

    internal static class SdInstaller
    {
        public const string ManifestName = "manifest.txt";
        public const string ReleaseUrl =
            "https://github.com/s8n/CivSwitchFS-kaiHEN/releases/download/20261201/kaiHEN-20261201-civswitchfs.zip";
        public const string ReleaseSha256 =
            "4D2C0AA9F242951CE166F915DABF47E8922D2A814051C2A94CFF85258A7FE31B";
        public const string SeedUrl =
            "https://github.com/ouncebrew/kaihen/releases/download/20261201.1/kaiHEN-20261201.1.zip";
        public const string SeedSha256 =
            "352AB7668B3BEAA2A096718BC9AEF687880DCDDAC31CA634B1229C5D6559D1BE";
        public static int CurrentSource = 0; // 0 CivSwitchFS, 1 SeedSow
        public static string CurrentFolder { get { return CurrentSource == 1 ? "sd-seedsow" : "sd"; } }

        public static string EnsureSource(string exeDir, Action<string> log, Action<int> progress)
        {
            string existing = SourceDirectory(exeDir);
            if (existing != null)
            {
                return existing;
            }
            if (string.IsNullOrEmpty(exeDir))
            {
                throw new InvalidOperationException("No folder for the SD files.");
            }

            string target = Path.Combine(exeDir, CurrentFolder);
            string url = CurrentSource == 1 ? SeedUrl : ReleaseUrl;
            string wantHash = CurrentSource == 1 ? SeedSha256 : ReleaseSha256;
            string temp = Path.Combine(Flasher.AppDirectory(),
                "sd-download-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                if (log != null) log("Downloading kaiHEN 20261201 SD files (21 MB)...");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (WebClient client = new WebClient())
                {
                    client.Headers["User-Agent"] = "switch2-safe-flasher";
                    client.DownloadFile(url, temp);
                }

                string hash = Sha256(temp);
                if (!string.Equals(hash, wantHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("SD release checksum mismatch: " + hash);
                }

                if (log != null) log("Extracting to " + target + "...");
                if (Directory.Exists(target))
                {
                    Directory.Delete(target, true);
                }
                Directory.CreateDirectory(target);

                using (ZipArchive archive = ZipFile.OpenRead(temp))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('/', '\\');
                        if (name.Equals("bootstrap.bin", StringComparison.OrdinalIgnoreCase)) {
                            string bdest = Path.Combine(target, "kaihen", "bin", "bootstrap.bin");
                            Directory.CreateDirectory(Path.GetDirectoryName(bdest));
                            entry.ExtractToFile(bdest, true);
                            continue;
                        }
                        if (!name.StartsWith("sdcard\\", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        string relative = name.Substring("sdcard\\".Length);
                        if (relative.Length == 0 || relative.EndsWith("\\", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        string destination = Path.Combine(target, relative);
                        string folder = Path.GetDirectoryName(destination);
                        if (!string.IsNullOrEmpty(folder))
                        {
                            Directory.CreateDirectory(folder);
                        }
                        entry.ExtractToFile(destination, true);
                    }
                }

                WriteManifest(target);
                if (log != null) log("SD files ready: " + target);
                return target;
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }

        private static void WriteManifest(string root)
        {
            StringBuilder text = new StringBuilder();
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length + 1);
                text.Append(Sha256(file));
                text.Append('|');
                text.Append(new FileInfo(file).Length);
                text.Append('|');
                text.AppendLine(relative);
            }
            File.WriteAllText(Path.Combine(root, ManifestName), text.ToString(), Encoding.ASCII);
        }

        public static string SourceDirectory(string exeDir)
        {
            List<string> candidates = new List<string>();
            string env = Environment.GetEnvironmentVariable("SWITCH2_SD_SOURCE");
            if (!string.IsNullOrEmpty(env))
            {
                candidates.Add(env);
            }
            if (!string.IsNullOrEmpty(exeDir))
            {
                candidates.Add(Path.Combine(exeDir, CurrentFolder));
                candidates.Add(Path.Combine(exeDir, "..", CurrentFolder));
            }
            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (File.Exists(Path.Combine(full, ManifestName)))
                    {
                        return full;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        public static List<SdEntry> LoadManifest(string sourceDir)
        {
            List<SdEntry> entries = new List<SdEntry>();
            string path = Path.Combine(sourceDir, ManifestName);
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }
                string[] parts = line.Split('|');
                if (parts.Length != 3)
                {
                    throw new InvalidDataException("Bad manifest line: " + line);
                }
                SdEntry entry = new SdEntry();
                entry.Hash = parts[0].Trim().ToUpperInvariant();
                entry.Size = long.Parse(parts[1].Trim());
                entry.Relative = parts[2].Trim();
                entries.Add(entry);
            }
            if (entries.Count == 0)
            {
                throw new InvalidDataException("Empty SD manifest.");
            }
            return entries;
        }

        public static long NeededBytes(List<SdEntry> entries)
        {
            long total = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                total += entries[i].Size;
            }
            return total;
        }

        public static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(file);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("X2"));
                }
                return sb.ToString();
            }
        }

        public static void Copy(
            string sourceDir,
            string destinationRoot,
            Action<int, string> progress)
        {
            List<SdEntry> entries = LoadManifest(sourceDir);
            long total = NeededBytes(entries);
            long done = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                SdEntry entry = entries[i];
                string from = Path.Combine(sourceDir, entry.Relative);
                string to = Path.Combine(destinationRoot, entry.Relative);

                if (!File.Exists(from))
                {
                    throw new FileNotFoundException("Missing source file", from);
                }
                if (new FileInfo(from).Length != entry.Size ||
                    !string.Equals(Sha256(from), entry.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Source file does not match the manifest: " + entry.Relative);
                }

                string folder = Path.GetDirectoryName(to);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.Copy(from, to, true);

                if (!string.Equals(Sha256(to), entry.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Copy verification failed: " + entry.Relative);
                }

                done += entry.Size;
                if (progress != null)
                {
                    int pct = total == 0 ? 100 : (int)((done * 100) / total);
                    progress(pct, entry.Relative);
                }
            }
        }
    }

    internal static class FirmwareSources
    {
        public static void Ensure(string exeDir)
        {
            if (string.IsNullOrEmpty(exeDir))
            {
                return;
            }

            string bridge = Path.Combine(exeDir, "source", "CivSwitch-SerialBridge", "esp32-bridge");
            Directory.CreateDirectory(Path.Combine(bridge, "tools"));

            WriteIfMissing("bridge.ino", Path.Combine(bridge, "esp32-bridge.ino"));
            WriteIfMissing("bridge_types.h", Path.Combine(bridge, "bridge_types.h"));
            WriteIfMissing("gen_payloads.py", Path.Combine(bridge, "tools", "gen_payloads.py"));
        }

        private static void WriteIfMissing(string resource, string path)
        {
            if (File.Exists(path))
            {
                return;
            }
            using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (source == null)
                {
                    throw new InvalidOperationException("Embedded source missing: " + resource);
                }
                using (FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(file);
                }
            }
        }
    }

    internal sealed class BusyForm : Form
    {
        public Exception Error;

        public BusyForm(string title, string message, Action work)
        {
            Text = title;
            ClientSize = new Size(420, 120);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);

            Label label = new Label();
            label.Text = message;
            label.Bounds = new Rectangle(16, 16, 388, 44);
            Controls.Add(label);

            ProgressBar bar = new ProgressBar();
            bar.Bounds = new Rectangle(16, 68, 388, 16);
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 30;
            Controls.Add(bar);

            Shown += delegate
            {
                Task.Run(delegate
                {
                    try
                    {
                        work();
                    }
                    catch (Exception ex)
                    {
                        Error = ex;
                    }
                    finally
                    {
                        BeginInvoke((Action)Close);
                    }
                });
            };
        }
    }

    internal sealed class CreditsForm : Form
    {
        public CreditsForm()
        {
            Text = "Credits";
            ClientSize = new Size(520, 390);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);

            Label title = new Label();
            title.Text = "CivSwitchFS-kaiHEN Safe Edition";
            title.Bounds = new Rectangle(18, 14, 480, 24);
            title.Font = new Font("Segoe UI", 12F, FontStyle.Bold);
            Controls.Add(title);

            Label note = new Label();
            note.Text = "Built on other people's work. Keep their notices.";
            note.Bounds = new Rectangle(18, 40, 480, 20);
            note.ForeColor = Color.FromArgb(107, 107, 107);
            Controls.Add(note);

            TextBox list = new TextBox();
            list.Multiline = true;
            list.ReadOnly = true;
            list.ScrollBars = ScrollBars.Vertical;
            list.Bounds = new Rectangle(18, 68, 484, 270);
            list.Font = new Font("Consolas", 9F);
            list.Text =
                "Gezine" + Environment.NewLine +
                "    CivSwitch, Remote JS Loader, save-XSS trigger installer" + Environment.NewLine +
                Environment.NewLine +
                "Nerisma" + Environment.NewLine +
                "    CivSwitchFS: the fsp-srv promotion and persistence research" + Environment.NewLine +
                Environment.NewLine +
                "s8n" + Environment.NewLine +
                "    CivSwitchFS-kaiHEN: kaiHEN integration, persistent image, tooling" + Environment.NewLine +
                Environment.NewLine +
                "Ave" + Environment.NewLine +
                "    kaiHEN compatibility updates and release packaging" + Environment.NewLine +
                Environment.NewLine +
                "Kurumuz" + Environment.NewLine +
                "    improved ns2jb fork that laid the filesystem groundwork" + Environment.NewLine +
                Environment.NewLine +
                "Alula" + Environment.NewLine +
                "    thanks" + Environment.NewLine +
                Environment.NewLine +
                "Dr Yenyen" + Environment.NewLine + "    testing" + Environment.NewLine + Environment.NewLine + "Anonymous" + Environment.NewLine + "    testing" + Environment.NewLine + Environment.NewLine + "Also upstream:" + Environment.NewLine +
                "    Slapah      ns2jb filesystem port to CivSwitch" + Environment.NewLine +
                "    Pepsipu     ns2jb fork" + Environment.NewLine +
                "    Netflix-N-Hack / ufm42    chat-XSS core references" + Environment.NewLine +
                "    Element2424    Pico-Switch-Controller base" + Environment.NewLine;
            list.TabStop = false;
            Controls.Add(list);

            Button close = new Button();
            close.Text = "Close";
            close.Bounds = new Rectangle(424, 348, 80, 28);
            close.Click += delegate { Close(); };
            Controls.Add(close);
        }
    }

    internal sealed class PicoForm : Form
    {
        private readonly ComboBox variant;
        private readonly Label status;
        private readonly Button flash;
        private readonly string picoDir;

        public PicoForm(string exeDir)
        {
            Text = "Flash Pico (BOOTSEL)";
            ClientSize = new Size(520, 250);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);
            picoDir = Path.Combine(exeDir, "pico");

            Controls.Add(new Label { Text = "1. Hold BOOTSEL  2. plug the Pico USB  3. release  4. press FLASH", Bounds = new Rectangle(16, 14, 490, 40) });
            variant = new ComboBox();
            variant.Bounds = new Rectangle(16, 62, 300, 24);
            variant.DropDownStyle = ComboBoxStyle.DropDownList;
            variant.Items.Add("Pico 1 (RP2040) - US");
            variant.Items.Add("Pico 1 (RP2040) - JIS");
            variant.Items.Add("Pico 2 (RP2350) - US");
            variant.Items.Add("Pico 2 (RP2350) - JIS");
            variant.SelectedIndex = 0;
            Controls.Add(variant);

            Button refresh = new Button();
            refresh.Text = "Refresh";
            refresh.Bounds = new Rectangle(330, 60, 80, 26);
            refresh.Click += delegate { Detect(); };
            Controls.Add(refresh);

            flash = new Button();
            flash.Text = "FLASH";
            flash.Bounds = new Rectangle(16, 100, 120, 30);
            flash.Click += delegate { Flash(); };
            Controls.Add(flash);

            status = new Label();
            status.Bounds = new Rectangle(16, 140, 490, 60);
            status.Text = "Waiting for a BOOTSEL drive (RPI-RP2 or RP2350).";
            Controls.Add(status);

            Button close = new Button();
            close.Text = "Close";
            close.Bounds = new Rectangle(424, 208, 80, 28);
            close.Click += delegate { Close(); };
            Controls.Add(close);

            Detect();
            System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
            watch.Interval = 1500;
            watch.Tick += delegate { Detect(); };
            watch.Start();
            FormClosed += delegate { watch.Stop(); watch.Dispose(); };
        }

        private string FindDrive()
        {
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    string label = d.VolumeLabel == null ? "" : d.VolumeLabel.ToUpperInvariant();
                    string info = Path.Combine(d.RootDirectory.FullName, "INFO_UF2.TXT");
                    if (label.Contains("RPI-RP2") || label.Contains("RP2350") || File.Exists(info))
                    {
                        return d.RootDirectory.FullName;
                    }
                }
                catch { }
            }
            return null;
        }

        private void Detect()
        {
            string drive = FindDrive();
            flash.Enabled = drive != null;
            if (drive == null) { status.Text = "No BOOTSEL drive found. Hold BOOTSEL and plug the Pico in."; return; }
            string info = Path.Combine(drive, "INFO_UF2.TXT");
            string model = "";
            try { if (File.Exists(info)) model = File.ReadAllText(info); } catch { }
            if (model.IndexOf("Pico 2", StringComparison.OrdinalIgnoreCase) >= 0) variant.SelectedIndex = 2;
            else if (model.IndexOf("Pico", StringComparison.OrdinalIgnoreCase) >= 0) variant.SelectedIndex = 0;
            status.Text = "Found " + drive + (model.Length > 0 ? " (" + (model.Split('\n')[0].Trim()) + ")" : "");
        }

        private void Flash()
        {
            string drive = FindDrive();
            if (drive == null) { status.Text = "No BOOTSEL drive. Hold BOOTSEL, plug in, then press Refresh."; return; }
            string[] names = { "civ7-pico1.uf2", "civ7-pico1-jis.uf2", "civ7-pico2.uf2", "civ7-pico2-jis.uf2" };
            string source = Path.Combine(picoDir, names[variant.SelectedIndex]);
            if (!File.Exists(source)) { status.Text = "Missing " + source; return; }
            try
            {
                string target = Path.Combine(drive, Path.GetFileName(source));
                File.Copy(source, target, true);
                status.Text = "Flashed " + Path.GetFileName(source) + " to " + drive + ". The Pico reboots by itself.";
            }
            catch (Exception ex) { status.Text = "Flash failed: " + ex.Message; }
        }
    }
    internal sealed class SdCardForm : Form
    {
        private readonly ListView list;
        private readonly Label summary;
        private readonly Label status;
        private readonly ProgressBar bar;
        private readonly Button install;
        private readonly Button refresh;
        private string sourceDir;
        private bool busy;

        public SdCardForm(string exeDir)
        {
            Text = "SD card files";
            ClientSize = new Size(640, 430);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);

            sourceDir = SdInstaller.SourceDirectory(exeDir);

            list = new ListView();
            list.Bounds = new Rectangle(16, 44, 608, 200);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.Columns.Add("Drive", 60);
            list.Columns.Add("Label", 130);
            list.Columns.Add("Type", 90);
            list.Columns.Add("Size", 95);
            list.Columns.Add("Free", 95);
            list.Columns.Add("File system", 100);
            list.SelectedIndexChanged += delegate { UpdateSelection(); };
            list.TabStop = false;
            Controls.Add(list);

            Controls.Add(new Label
            {
                Text = "SD card to write",
                Location = new Point(16, 16),
                AutoSize = true,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold)
            });

            refresh = new Button();
            refresh.Text = "Refresh";
            refresh.Bounds = new Rectangle(16, 254, 90, 28);
            refresh.Click += delegate { FillDrives(); };
            Controls.Add(refresh);

            summary = new Label();
            summary.Bounds = new Rectangle(16, 292, 608, 40);
            summary.Text = "Select a card. Nothing is written until you press INJECT.";
            Controls.Add(summary);

            bar = new ProgressBar();
            bar.Bounds = new Rectangle(16, 338, 608, 14);
            bar.Minimum = 0;
            bar.Maximum = 100;
            Controls.Add(bar);

            status = new Label();
            status.Bounds = new Rectangle(16, 358, 608, 22);
            status.Text = "";
            Controls.Add(status);

            install = new Button();
            install.Text = "INJECT";
            install.Bounds = new Rectangle(434, 390, 100, 30);
            install.Enabled = false;
            install.Click += delegate { Inject(); };
            Controls.Add(install);

            Button close = new Button();
            close.Text = "Close";
            close.Bounds = new Rectangle(544, 390, 80, 30);
            close.Click += delegate { Close(); };
            Controls.Add(close);

            if (sourceDir == null)
            {
                summary.Text = "SD source folder not found (expected sd\\manifest.txt next to the app).";
                install.Enabled = false;
            }
            else
            {
                try
                {
                    long needed = SdInstaller.NeededBytes(SdInstaller.LoadManifest(sourceDir));
                    summary.Text = "Source: " + sourceDir + "  \u00b7  needs " +
                        (needed / (1024.0 * 1024.0)).ToString("0.0") + " MB";
                }
                catch (Exception ex)
                {
                    summary.Text = "Source manifest error: " + ex.Message;
                    sourceDir = null;
                }
            }

            FillDrives();
        }

        private void FillDrives()
        {
            list.Items.Clear();
            install.Enabled = false;

            List<DriveInfo> drives = new List<DriveInfo>();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType == DriveType.CDRom ||
                        drive.DriveType == DriveType.Network)
                    {
                        continue;
                    }
                    drives.Add(drive);
                }
                catch
                {
                }
            }
            drives.Sort(delegate(DriveInfo a, DriveInfo b)
            {
                int ra = a.DriveType == DriveType.Removable ? 0 : 1;
                int rb = b.DriveType == DriveType.Removable ? 0 : 1;
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            for (int i = 0; i < drives.Count; i++)
            {
                DriveInfo drive = drives[i];
                ListViewItem item = new ListViewItem(drive.Name);
                item.SubItems.Add(SafeLabel(drive));
                item.SubItems.Add(drive.DriveType.ToString());
                item.SubItems.Add((drive.TotalSize / (1024.0 * 1024.0)).ToString("0") + " MB");
                item.SubItems.Add((drive.AvailableFreeSpace / (1024.0 * 1024.0)).ToString("0") + " MB");
                item.SubItems.Add(SafeFormat(drive));
                item.Tag = drive;
                list.Items.Add(item);
            }

            status.Text = drives.Count == 0
                ? "No drives found. Insert the SD card, then press Refresh."
                : "Select the SD card, then press INJECT. No automatic writes.";
        }

        private static string SafeLabel(DriveInfo drive)
        {
            try { return drive.VolumeLabel; } catch { return ""; }
        }

        private static string SafeFormat(DriveInfo drive)
        {
            try { return drive.DriveFormat; } catch { return ""; }
        }

        private void UpdateSelection()
        {
            if (busy || sourceDir == null || list.SelectedItems.Count != 1)
            {
                install.Enabled = false;
                return;
            }

            DriveInfo drive = list.SelectedItems[0].Tag as DriveInfo;
            long needed;
            try
            {
                needed = SdInstaller.NeededBytes(SdInstaller.LoadManifest(sourceDir));
            }
            catch (Exception ex)
            {
                status.Text = "Manifest error: " + ex.Message;
                install.Enabled = false;
                return;
            }

            if (drive == null || !drive.IsReady)
            {
                install.Enabled = false;
                return;
            }

            long margin = 2L * 1024 * 1024;
            bool fits = drive.AvailableFreeSpace >= needed + margin;
            summary.Text = drive.Name + " " + SafeLabel(drive) + "  \u00b7  free " +
                (drive.AvailableFreeSpace / (1024.0 * 1024.0)).ToString("0.0") +
                " MB  \u00b7  needs " + (needed / (1024.0 * 1024.0)).ToString("0.0") + " MB";
            install.Enabled = fits;
            status.Text = fits
                ? "Ready. INJECT writes the kaiHEN files to " + drive.Name + " only."
                : "Not enough free space on " + drive.Name + ".";
        }

        private async void Inject()
        {
            if (busy || sourceDir == null || list.SelectedItems.Count != 1)
            {
                return;
            }

            DriveInfo drive = list.SelectedItems[0].Tag as DriveInfo;
            if (drive == null)
            {
                return;
            }

            string destination = drive.RootDirectory.FullName;
            DialogResult answer = MessageBox.Show(
                this,
                "Write the kaiHEN 20261201 files to " + destination + " (" +
                SafeLabel(drive) + ")?\r\n\r\n" +
                "Existing kaihen, switch and hbmenu.nro files are overwritten. " +
                "Nothing else on the card is touched.",
                "Inject SD files",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                return;
            }

            busy = true;
            install.Enabled = false;
            refresh.Enabled = false;
            bar.Value = 0;
            status.Text = "Writing " + destination + "...";

            bool ok = false;
            try
            {
                string root = destination;
                await Task.Run(delegate
                {
                    SdInstaller.Copy(sourceDir, root, delegate(int pct, string rel)
                    {
                        Ui(delegate
                        {
                            bar.Value = Math.Max(0, Math.Min(100, pct));
                            status.Text = "Writing " + rel;
                        });
                    });
                });
                ok = true;
            }
            catch (Exception ex)
            {
                status.Text = "Failed: " + ex.Message;
            }

            busy = false;
            refresh.Enabled = true;
            UpdateSelection();

            if (ok)
            {
                bar.Value = 100;
                status.Text = "Done. " + destination + " has the 20261201 files.";
                MessageBox.Show(
                    this,
                    "SD card written and every file verified against the manifest.",
                    "Done",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(
                    this,
                    status.Text,
                    "SD inject failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void Ui(Action action)
        {
            if (InvokeRequired)
            {
                BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private static readonly Color Red = Color.FromArgb(230, 0, 18);
        private static readonly Color RedDark = Color.FromArgb(193, 0, 15);
        private static readonly Color Cyan = Color.FromArgb(0, 195, 227);
        private static readonly Color Ink = Color.FromArgb(26, 26, 26);
        private static readonly Color Muted = Color.FromArgb(107, 107, 107);
        private static readonly Color Green = Color.FromArgb(30, 160, 90);
        private static readonly Color Amber = Color.FromArgb(225, 150, 20);
        private static readonly Color Blue = Color.FromArgb(0, 130, 200);

        private Label lblStatus;
        private Label lblDetail;
        private Label lblPort;
        private Label lblTitle2;
        private Label lblTitle1;
        private Button btnFlash;
        private Button btnUpdate;
        private Button btnSd;
        private Button btnCredits;
        private Button btnSetup;
        private Button btnPico;
        private Label lblPico;
        private ComboBox fwSelect;
        private Panel dot;
        private Panel progressTrack;
        private Panel progressFill;
        private Panel logPanel;
        private Label logLabel;
        private System.Windows.Forms.Timer scanTimer;
        private BoardInfo board;
        private bool scanning;
        private bool flashing;
        private bool updating;
        private bool detectErrorShown;
        private string newerUpstream;
        private bool autoRun;

        public MainForm()
        {
            Text = "CivSwitchFS-kaiHEN Safe Edition Flasher";
            ClientSize = new Size(660, 552);
            BackColor = Red;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 9F);

            try
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            BuildUi();

            System.Windows.Forms.Timer picoTimer = new System.Windows.Forms.Timer();
            picoTimer.Interval = 1500;
            picoTimer.Tick += delegate
            {
                string drive = FindBootsel();
                if (lblPico != null)
                {
                    lblPico.Text = drive == null ? "pico: not in BOOTSEL" : "pico: BOOTSEL " + drive;
                    lblPico.ForeColor = drive == null ? Muted : Green;
                }
            };
            picoTimer.Start();
            FormClosing += delegate { picoTimer.Stop(); picoTimer.Dispose(); };
            scanTimer = new System.Windows.Forms.Timer();
            scanTimer.Interval = 2500;
            scanTimer.Tick += delegate
            {
                if (!scanning && !flashing && !updating && board == null)
                {
                    BeginScan();
                }
            };

            Shown += delegate
            {
                lblTitle2.Left = lblTitle1.Left;
                lblTitle2.Top = lblTitle1.Bottom - 2;
                BeginScan();
                CheckUpstream();
                CheckSdSources();
            };

            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (flashing || updating)
                {
                    e.Cancel = true;
                    MessageBox.Show(
                        this,
                        flashing
                            ? "The flash is still running. Wait for it to finish before closing."
                            : "The firmware update is still running. Wait for it to finish before closing.",
                        flashing ? "Flashing" : "Updating",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            };
        }

        private void BuildUi()
        {
            SuspendLayout();

            Panel card = new Panel();
            card.Bounds = new Rectangle(24, 24, 612, 504);
            card.BackColor = Color.White;
            card.Region = RoundedRegion(new Rectangle(0, 0, card.Width, card.Height), 26);
            card.SizeChanged += delegate
            {
                card.Region = RoundedRegion(new Rectangle(0, 0, card.Width, card.Height), 26);
            };
            Controls.Add(card);

            Panel accentLeft = new Panel();
            accentLeft.Bounds = new Rectangle(0, 0, 308, 8);
            accentLeft.BackColor = Cyan;
            card.Controls.Add(accentLeft);

            Panel accentRight = new Panel();
            accentRight.Bounds = new Rectangle(304, 0, 308, 8);
            accentRight.BackColor = Red;
            card.Controls.Add(accentRight);

            Panel joyLeft = RoundedPanel(Cyan, new Rectangle(30, 28, 20, 34), 9);
            card.Controls.Add(joyLeft);
            Panel joyLeftDot = RoundedPanel(Color.White, new Rectangle(7, 7, 6, 6), 3);
            joyLeft.Controls.Add(joyLeftDot);

            Panel joyRight = RoundedPanel(Red, new Rectangle(54, 28, 20, 34), 9);
            card.Controls.Add(joyRight);
            Panel joyRightDot = RoundedPanel(Color.White, new Rectangle(7, 7, 6, 6), 3);
            joyRight.Controls.Add(joyRightDot);

            Font titleFont = new Font("Segoe UI", 16F, FontStyle.Bold, GraphicsUnit.Point);
            lblTitle1 = MakeLabel("CivSwitchFS-kaiHEN", 88, 12, titleFont, Ink);
            card.Controls.Add(lblTitle1);
            lblTitle2 = MakeLabel("Safe Edition", 88, 38, titleFont, Red);
            card.Controls.Add(lblTitle2);

            card.Controls.Add(MakeLabel(
                "ESP32 / ESP32-S2 / ESP32-S3  \u00b7  CIVSWITCHFS-KAIHEN INSTALLER",
                90, 70,
                new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Muted));

            Panel divider = new Panel();
            divider.Bounds = new Rectangle(30, 100, 552, 1);
            divider.BackColor = Color.FromArgb(236, 236, 236);
            card.Controls.Add(divider);

            dot = new Panel();
            dot.Bounds = new Rectangle(30, 120, 10, 10);
            dot.BackColor = Amber;
            dot.Region = RoundedRegion(new Rectangle(0, 0, 10, 10), 5);
            card.Controls.Add(dot);

            lblStatus = MakeLabel("Looking for ESP32...", 48, 111,
                new Font("Segoe UI", 12F, FontStyle.Bold), Ink);
            card.Controls.Add(lblStatus);

            lblDetail = MakeLabel("Checking USB serial ports.", 48, 140,
                new Font("Segoe UI", 9.5F), Muted);
            card.Controls.Add(lblDetail);

            lblPort = MakeLabel("", 48, 162,
                new Font("Segoe UI", 8.5F), Muted);
            card.Controls.Add(lblPort);

            btnFlash = new Button();
            btnFlash.Bounds = new Rectangle(30, 190, 552, 62);
            btnFlash.Text = "WAITING FOR BOARD";
            btnFlash.Font = new Font("Segoe UI", 14F, FontStyle.Bold);
            btnFlash.ForeColor = Color.White;
            btnFlash.BackColor = Color.FromArgb(200, 200, 200);
            btnFlash.FlatStyle = FlatStyle.Flat;
            btnFlash.FlatAppearance.BorderSize = 0;
            btnFlash.FlatAppearance.MouseOverBackColor = RedDark;
            btnFlash.FlatAppearance.MouseDownBackColor = RedDark;
            btnFlash.Cursor = Cursors.Hand;
            btnFlash.Enabled = false;
            btnFlash.Region = RoundedRegion(new Rectangle(0, 0, 552, 62), 14);
            btnFlash.SizeChanged += delegate
            {
                btnFlash.Region = RoundedRegion(new Rectangle(0, 0, btnFlash.Width, btnFlash.Height), 14);
            };
            btnFlash.MouseEnter += delegate
            {
                if (btnFlash.Enabled) btnFlash.BackColor = RedDark;
            };
            btnFlash.MouseLeave += delegate
            {
                if (btnFlash.Enabled) btnFlash.BackColor = Red;
            };
            btnFlash.EnabledChanged += delegate
            {
                btnFlash.BackColor = btnFlash.Enabled ? Red : Color.FromArgb(200, 200, 200);
            };
            btnFlash.Click += btnFlash_Click;
            card.Controls.Add(btnFlash);

            progressTrack = new Panel();
            progressTrack.Bounds = new Rectangle(30, 272, 552, 8);
            progressTrack.BackColor = Color.FromArgb(239, 239, 239);
            progressTrack.Region = RoundedRegion(new Rectangle(0, 0, 552, 8), 4);
            card.Controls.Add(progressTrack);

            progressFill = new Panel();
            progressFill.Bounds = new Rectangle(0, 0, 0, 8);
            progressFill.BackColor = Red;
            progressTrack.Controls.Add(progressFill);

            card.Controls.Add(MakeLabel("FLASH LOG", 30, 294,
                new Font("Segoe UI", 8F, FontStyle.Bold), Muted));

            logPanel = new Panel();
            logPanel.Bounds = new Rectangle(30, 312, 552, 124);
            logPanel.BackColor = Color.FromArgb(23, 23, 23);
            logPanel.AutoScroll = true;
            card.Controls.Add(logPanel);

            logLabel = new Label();
            logLabel.AutoSize = true;
            logLabel.MaximumSize = new Size(510, 0);
            logLabel.Location = new Point(8, 6);
            logLabel.BackColor = Color.FromArgb(23, 23, 23);
            logLabel.ForeColor = Color.FromArgb(232, 232, 232);
            logLabel.Font = new Font("Consolas", 8.25F);
            logLabel.Text = "Ready. Plug in an ESP32, ESP32-S2 or ESP32-S3 with a USB data cable.\r\n";
            logPanel.Controls.Add(logLabel);

            btnSetup = new Button();
            btnSetup.Bounds = new Rectangle(30, 440, 232, 24);
            btnSetup.Text = "SETUP TOOLS (node / python / arduino-cli)";
            btnSetup.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            btnSetup.ForeColor = Muted;
            btnSetup.BackColor = Color.White;
            btnSetup.FlatStyle = FlatStyle.Flat;
            btnSetup.FlatAppearance.BorderSize = 1;
            btnSetup.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btnSetup.Cursor = Cursors.Hand;
            btnSetup.Click += delegate { RunSetup(); };
            card.Controls.Add(btnSetup);
            btnPico = new Button();
            btnPico.Bounds = new Rectangle(300, 440, 180, 24);
            btnPico.Text = "FLASH PICO (BOOTSEL)";
            btnPico.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            btnPico.ForeColor = Muted;
            btnPico.BackColor = Color.White;
            btnPico.FlatStyle = FlatStyle.Flat;
            btnPico.FlatAppearance.BorderSize = 1;
            btnPico.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btnPico.Cursor = Cursors.Hand;
            btnPico.Click += delegate { OpenPico(); };
            card.Controls.Add(btnPico);
            lblPico = MakeLabel("pico: not in BOOTSEL", 486, 444, new Font("Segoe UI", 7.5F, FontStyle.Bold), Muted);
            card.Controls.Add(lblPico);

            fwSelect = new ComboBox();
            fwSelect.Bounds = new Rectangle(30, 468, 232, 24);
            fwSelect.DropDownStyle = ComboBoxStyle.DropDownList;
            fwSelect.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            fwSelect.Items.Add("CivSwitchFS-kaiHEN");
            fwSelect.SelectedIndex = 0;
            card.Controls.Add(fwSelect);

            btnUpdate = new Button();
            btnUpdate.Bounds = new Rectangle(396, 468, 186, 24);
            btnUpdate.Text = "UPDATE FROM S8N";
            btnUpdate.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            btnUpdate.ForeColor = Blue;
            btnUpdate.BackColor = Color.White;
            btnUpdate.FlatStyle = FlatStyle.Flat;
            btnUpdate.FlatAppearance.BorderSize = 1;
            btnUpdate.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btnUpdate.Cursor = Cursors.Hand;
            btnUpdate.Click += btnUpdate_Click;
            card.Controls.Add(btnUpdate);

            btnCredits = new Button();
            btnCredits.Bounds = new Rectangle(300, 468, 86, 24);
            btnCredits.Text = "CREDITS";
            btnCredits.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            btnCredits.ForeColor = Muted;
            btnCredits.BackColor = Color.White;
            btnCredits.FlatStyle = FlatStyle.Flat;
            btnCredits.FlatAppearance.BorderSize = 1;
            btnCredits.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btnCredits.Cursor = Cursors.Hand;
            btnCredits.Click += delegate
            {
                using (CreditsForm form = new CreditsForm())
                {
                    form.ShowDialog(this);
                }
            };
            card.Controls.Add(btnCredits);

            btnSd = new Button();
            btnSd.Bounds = new Rectangle(322, 16, 150, 26);
            btnSd.Text = "SD CIV7 FILES";
            btnSd.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            btnSd.ForeColor = Blue;
            btnSd.BackColor = Color.White;
            btnSd.FlatStyle = FlatStyle.Flat;
            btnSd.FlatAppearance.BorderSize = 1;
            btnSd.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btnSd.Cursor = Cursors.Hand;
            btnSd.Click += delegate { SdInstaller.CurrentSource = 0; OpenSdCards(); };
            card.Controls.Add(btnSd);


            ResumeLayout(false);
        }

        private static Label MakeLabel(string text, int x, int y, Font font, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = new Point(x, y);
            label.AutoSize = true;
            label.Font = font;
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            return label;
        }

        private static Panel RoundedPanel(Color color, Rectangle bounds, int radius)
        {
            Panel panel = new Panel();
            panel.Bounds = bounds;
            panel.BackColor = color;
            panel.Region = RoundedRegion(new Rectangle(0, 0, bounds.Width, bounds.Height), radius);
            return panel;
        }

        private static Region RoundedRegion(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int max = Math.Min(rect.Width, rect.Height) / 2;
            if (radius > max) radius = max;
            if (radius <= 0)
            {
                path.AddRectangle(rect);
                Region plain = new Region(path);
                path.Dispose();
                return plain;
            }

            int d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            Region region = new Region(path);
            path.Dispose();
            return region;
        }

        private async void BeginScan()
        {
            if (scanning || flashing)
            {
                return;
            }

            scanning = true;
            board = null;
            btnFlash.Enabled = false;
            btnFlash.Text = "WAITING FOR BOARD";
            SetStatus("Looking for ESP32...", "Checking USB serial ports.", Amber);
            lblPort.Text = "";
            scanTimer.Stop();

            BoardInfo found = null;
            try
            {
                found = await Task.Run(delegate
                {
                    return Flasher.FindBoard(delegate(string message)
                    {
                        Ui(delegate
                        {
                            if (!scanning)
                            {
                                return;
                            }
                            lblPort.Text = message;
                        });
                    });
                });
            }
            catch (Exception ex)
            {
                if (!detectErrorShown) { detectErrorShown = true; AppendLog("Detect error: " + ex.Message); }
            }

            scanning = false;

            if (found != null)
            {
                board = found;
                scanTimer.Stop();
                SetStatus(
                    found.Chip + " ready",
                    "Click FLASH. This writes CivSwitchFS-kaiHEN Safe Edition.",
                    Green);
                lblPort.Text = found.Port + "  \u00b7  " + found.Chip +
                    (found.Mac.Length > 0 ? "  \u00b7  " + found.Mac : "");
                btnFlash.Text = "FLASH FIRMWARE";
                btnFlash.Enabled = true;
                btnFlash.Select();
            }
            else
            {
                SetStatus(
                    "No board found",
                    "Plug in an ESP32, ESP32-S2 or ESP32-S3 with a USB data cable.",
                    Amber);
                lblPort.Text = "No supported board detected";
                scanTimer.Start();
            }
        }

        public static string FindUpdaterForTest(string exeDir)
        {
            return FindUpdaterScript(exeDir);
        }

        private static string FindBootsel()
        {
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    string label = d.VolumeLabel == null ? "" : d.VolumeLabel.ToUpperInvariant();
                    if (label.Contains("RPI-RP2") || label.Contains("RP2350")) return d.Name;
                }
                catch { }
            }
            return null;
        }
        private static string FindUpdaterScript(string exeDir)
        {
            List<string> candidates = new List<string>();
            string env = Environment.GetEnvironmentVariable("SWITCH2_UPDATE_SCRIPT");
            if (!string.IsNullOrEmpty(env))
            {
                candidates.Add(env);
            }
            if (!string.IsNullOrEmpty(exeDir))
            {
                candidates.Add(Path.Combine(exeDir, "update_firmware.ps1"));
                candidates.Add(Path.Combine(exeDir, "..", "update_firmware.ps1"));
                candidates.Add(Path.Combine(exeDir, "..", "flasher-app", "update_firmware.ps1"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    string full = Path.GetFullPath(candidates[i]);
                    if (File.Exists(full))
                    {
                        return full;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        private static string UpdaterRoot(string script)
        {
            DirectoryInfo dir = new DirectoryInfo(Path.GetDirectoryName(script));
            if (dir.Name.Equals("flasher-app", StringComparison.OrdinalIgnoreCase) &&
                dir.Parent != null)
            {
                return dir.Parent.FullName;
            }
            return dir.FullName;
        }

        private void RunSetup()
        {
            if (updating || flashing) return;
            string exeDir = "";
            try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
            string script = null;
            string[] candidates = new string[] { Path.Combine(exeDir, "install_prerequisites.ps1"), Path.Combine(exeDir, "..", "flasher-app", "install_prerequisites.ps1") };
            for (int i = 0; i < candidates.Length; i++) { try { if (File.Exists(Path.GetFullPath(candidates[i]))) { script = Path.GetFullPath(candidates[i]); break; } } catch { } }
            if (script == null) { MessageBox.Show(this, "install_prerequisites.ps1 is missing next to the app.", "Setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            if (MessageBox.Show(this, "Install everything needed (Node.js, Python, arduino-cli, ESP32 core, USB drivers) now?\r\n\r\nIt runs automatically. Takes several minutes.", "One-click setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) != DialogResult.Yes) return;

            string root = Path.GetDirectoryName(script);
            string tools = Path.Combine(root, "tools");
            string log = Path.Combine(root, "setup.log");
            try { Directory.CreateDirectory(tools); } catch { }
            try { File.Delete(Path.Combine(tools, ".setup-ok")); } catch { }
            try { File.Delete(Path.Combine(tools, ".setup-fail")); } catch { }
            try { if (File.Exists(log)) File.Delete(log); } catch { }

            updating = true;
            btnSetup.Enabled = false;
            logLabel.Text = "";
            AppendLog("Starting setup...");
            SetStatus("Installing prerequisites", "Downloads run in the background. This window updates when done.", Blue);

            try
            {
                string inner = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Root \"" + root + "\" -Drivers > \"" + log + "\" 2>&1";
                ProcessStartInfo info = new ProcessStartInfo("cmd.exe", "/c \"" + inner + "\"");
                info.UseShellExecute = true;
                info.Verb = "runas";
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.WorkingDirectory = root;
                Process.Start(info);
            }
            catch (Exception ex)
            {
                updating = false;
                btnSetup.Enabled = true;
                AppendLog("Setup not started: " + ex.Message);
                SetStatus("Setup failed", "Could not start elevated setup.", Red);
                return;
            }

            Task.Run(delegate
            {
                DateTime deadline = DateTime.UtcNow.AddMinutes(45);
                while (DateTime.UtcNow < deadline)
                {
                    if (File.Exists(Path.Combine(tools, ".setup-ok"))) { Ui(delegate { FinishSetup(true, log); }); return; }
                    if (File.Exists(Path.Combine(tools, ".setup-fail"))) { Ui(delegate { FinishSetup(false, log); }); return; }
                    Thread.Sleep(2000);
                }
                Ui(delegate { FinishSetup(false, log); });
            });
        }

        private void FinishSetup(bool ok, string logPath)
        {
            updating = false;
            btnSetup.Enabled = true;
            string tail = "";
            try { if (File.Exists(logPath)) { string[] lines = File.ReadAllLines(logPath); int start = Math.Max(0, lines.Length - 12); tail = string.Join("\r\n", lines, start, lines.Length - start); } } catch { }
            AppendLog(tail);
            if (ok)
            {
                SetStatus("Tools ready", "node, python, arduino-cli, ESP32 core and drivers installed.", Green);
                MessageBox.Show(this, "Everything is installed. You can use UPDATE FROM S8N now.", "Setup complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                SetStatus("Setup failed", "See setup.log next to the app.", Red);
                MessageBox.Show(this, "Setup did not finish. Log:\r\n\r\n" + (tail.Length > 1200 ? tail.Substring(tail.Length - 1200) : tail), "Setup failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void OpenPico()
        {
            if (updating || flashing) return;
            string exeDir = "";
            try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
            using (PicoForm form = new PicoForm(exeDir)) { form.ShowDialog(this); }
        }
        private void OpenSdCards()
        {
            if (updating || flashing)
            {
                return;
            }
            string exeDir = "";
            try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }

            if (SdInstaller.SourceDirectory(exeDir) == null)
            {
                DialogResult fetch = MessageBox.Show(
                    this,
                    "The SD card files are not next to the app.\r\n\r\n" +
                    "Download kaiHEN 20261201 (21 MB) now and keep them in the app folder?",
                    "SD card files",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button1);
                if (fetch != DialogResult.Yes)
                {
                    return;
                }

                using (BusyForm busy = new BusyForm(
                    "SD card files",
                    "Downloading and extracting kaiHEN 20261201...",
                    delegate { SdInstaller.EnsureSource(exeDir, null, null); }))
                {
                    busy.ShowDialog(this);
                    if (busy.Error != null)
                    {
                        MessageBox.Show(
                            this,
                            "Download failed: " + busy.Error.Message,
                            "SD card files",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return;
                    }
                }
            }

            using (SdCardForm form = new SdCardForm(exeDir))
            {
                form.ShowDialog(this);
            }
        }

        private static string HttpGet(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (WebClient client = new WebClient())
            {
                client.Headers["User-Agent"] = "switch2-safe-flasher";
                client.Encoding = Encoding.UTF8;
                return client.DownloadString(url);
            }
        }

        private async void CheckSdSources()
        {
            try
            {
                await Task.Run(delegate
                {
                    string[][] defs = new string[][]
                    {
                        new string[] {"https://api.github.com/repos/s8n/CivSwitchFS-kaiHEN/releases/latest", "sd"},
                    };

                    for (int i = 0; i < defs.Length; i++)
                    {
                        try
                        {
                            string json = HttpGet(defs[i][0]);
                            Match tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (!tag.Success) continue;
                            string folder = defs[i][1];
                            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                            string local = Path.Combine(exeDir, folder, "source.json");
                            string have = "";
                            if (File.Exists(local))
                            {
                                Match m = Regex.Match(File.ReadAllText(local), "\"tag\"\\s*:\\s*\"([^\"]+)\"");
                                if (m.Success) have = m.Groups[1].Value;
                            }
                            string remote = tag.Groups[1].Value;
                            Ui(delegate
                            {
                                AppendLog(have == remote
                                    ? "SD " + folder + ": up to date (" + remote + ")."
                                    : "SD " + folder + ": update available " + remote + " (have " + (have.Length > 0 ? have : "unknown") + ").");
                            });
                        }
                        catch { }
                    }
                });
            }
            catch { }
        }
        private async void CheckUpstream()
        {
            string head = null;
            string subject = null;
            try
            {
                await Task.Run(delegate
                {
                    string json = HttpGet(
                        "https://api.github.com/repos/s8n/CivSwitchFS-kaiHEN/commits/slop");
                    Match sha = Regex.Match(json, "\"sha\"\\s*:\\s*\"([0-9a-f]{40})\"");
                    if (sha.Success)
                    {
                        head = sha.Groups[1].Value;
                    }
                    Match message = Regex.Match(json, "\"message\"\\s*:\\s*\"([^\"\\\\]*)");
                    if (message.Success)
                    {
                        subject = message.Groups[1].Value;
                    }
                });
            }
            catch
            {
                return;
            }

            if (head == null)
            {
                return;
            }

            string local = Flasher.UpstreamSha();
            if (string.Equals(head, local, StringComparison.OrdinalIgnoreCase))
            {
                AppendLog("Up to date with s8n " + Flasher.UpstreamShort() + ".");
                return;
            }

            newerUpstream = head.Substring(0, 7);
            AppendLog("Update available: s8n " + newerUpstream +
                (subject == null ? "" : " (" + subject + ")") +
                ". Press UPDATE FROM S8N to rebuild.");
            Ui(delegate
            {
                btnUpdate.Text = "UPDATE " + newerUpstream.ToUpperInvariant();
                btnUpdate.ForeColor = Red;
            });

            if (Environment.GetEnvironmentVariable("SWITCH2_AUTO_UPDATE") == "1" &&
                !updating && !flashing)
            {
                autoRun = true;
                btnUpdate_Click(this, EventArgs.Empty);
            }
        }

        private async void btnUpdate_Click(object sender, EventArgs e)
        {
            if (updating || flashing)
            {
                return;
            }

            string exeDir = "";
            try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
            string script = FindUpdaterScript(exeDir);
            if (script == null)
            {
                MessageBox.Show(
                    this,
                    "Updater not found.\r\n\r\nPut update_firmware.ps1 next to the app (or in the " +
                    "flasher-app folder) and try again.",
                    "Update from s8n",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (!autoRun)
            {
                DialogResult answer = MessageBox.Show(
                    this,
                    "Download the latest CivSwitchFS-kaiHEN from s8n, rebuild the persistent payload, " +
                    "compile both ESP32 images and use them from now on?\r\n\r\n" +
                    "Needs node, python and arduino-cli on this PC. Takes a few minutes.",
                    "Update from s8n",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information,
                    MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    return;
                }
            }
            autoRun = false;

            try
            {
                string exeDirForSources = "";
                try { exeDirForSources = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
                FirmwareSources.Ensure(exeDirForSources);
            }
            catch (Exception ex)
            {
                AppendLog("Source extract failed: " + ex.Message);
            }

            updating = true;
            scanTimer.Stop();
            btnUpdate.Enabled = false;
            btnFlash.Enabled = false;
            logLabel.Text = "";
            SetProgress(0);
            AppendLog("Updater: " + script);
            SetStatus("Updating firmware...", "Building from s8n latest. Do not close the app.", Blue);

            string root = UpdaterRoot(script);
            int code = -1;
            try
            {
                code = await Task.Run(delegate
                {
                    ProcessStartInfo info = new ProcessStartInfo(
                        "powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -File \"" + script +
                        "\" -Root \"" + root + "\" -OutDir \"" +
                        Flasher.UpdateDirectory() + "\"");
                    info.UseShellExecute = false;
                    info.CreateNoWindow = true;
                    info.RedirectStandardOutput = true;
                    info.RedirectStandardError = true;
                    info.WorkingDirectory = root;
                    info.EnvironmentVariables["TEMP"] = Flasher.AppDirectory();
                    info.EnvironmentVariables["TMP"] = Flasher.AppDirectory();
                    info.EnvironmentVariables["PATH"] = Path.Combine(root, "tools", "node") + ";" + Path.Combine(root, "tools", "python") + ";" + Path.Combine(root, "tools", "arduino-cli") + ";" + Environment.GetEnvironmentVariable("PATH");

                    using (Process process = new Process())
                    {
                        process.StartInfo = info;
                        process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs ev)
                        {
                            if (ev.Data != null)
                            {
                                string evLine = ev.Data;
                                Ui(delegate { AppendLog(evLine); });
                            }
                        };
                        process.Start();
                        process.BeginErrorReadLine();

                        string line;
                        while ((line = process.StandardOutput.ReadLine()) != null)
                        {
                            string text = line;
                            Ui(delegate { AppendLog(text); });
                        }

                        process.WaitForExit();
                        return process.ExitCode;
                    }
                });
            }
            catch (Exception ex)
            {
                AppendLog("Update error: " + ex.Message);
            }

            updating = false;
            btnUpdate.Enabled = true;

            if (code == 0)
            {
                Flasher.ResetTools();
                string label = "upstream build";
                try
                {
                    Tools tools = Flasher.EnsureTools();
                    label = tools.FirmwareLabel;
                }
                catch (Exception ex)
                {
                    AppendLog("Firmware load error: " + ex.Message);
                }

                SetStatus("Firmware updated", "Ready to flash: " + label, Green);
                CheckUpstream();
                CheckSdSources();
                AppendLog("Firmware ready: " + label);
                Ui(delegate
                {
                    btnUpdate.Text = "UPDATE FROM S8N";
                    btnUpdate.ForeColor = Blue;
                });

                if (board != null)
                {
                    btnFlash.Text = "FLASH FIRMWARE";
                    btnFlash.Enabled = true;
                    if (Environment.GetEnvironmentVariable("SWITCH2_AUTO_FLASH") == "1")
                    {
                        await FlashBoard(false);
                    }
                    else
                    {
                        DialogResult flashNow = MessageBox.Show(
                            this,
                            "New firmware is built (" + label + ").\r\n\r\nFlash the board now?",
                            "Flash new firmware",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button1);
                        if (flashNow == DialogResult.Yes)
                        {
                            await FlashBoard(false);
                        }
                    }
                }
                else
                {
                    BeginScan();
                }
            }
            else
            {
                SetStatus("Update failed", "See the log. The built-in firmware stays active.", Red);
                AppendLog("Update failed with exit code " + code + ".");
                if (board != null)
                {
                    btnFlash.Text = "FLASH FIRMWARE";
                    btnFlash.Enabled = true;
                }
                else
                {
                    BeginScan();
                }
            }
        }

        private async void btnFlash_Click(object sender, EventArgs e)
        {
            await FlashBoard(true);
        }

        private async Task FlashBoard(bool confirm)
        {
            if (board == null || flashing || updating)
            {
                return;
            }

            if (confirm)
            {
                DialogResult answer = MessageBox.Show(
                    this,
                    "This erases the board flash and writes the current CivSwitchFS-kaiHEN Safe Edition firmware.\r\n\r\nContinue?",
                    "Flash board",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    return;
                }
            }

            Flasher.UseSeed = fwSelect != null && fwSelect.SelectedIndex == 1;
            flashing = true;
            scanning = false;
            scanTimer.Stop();
            btnFlash.Enabled = false;
            btnFlash.Text = "FLASHING...";
            logLabel.Text = "";
            SetProgress(0);
            SetStatus("Flashing...", "Do not unplug the board.", Blue);
            AppendLog("Flashing " + board.Port + "...");

            bool ok = false;
            try
            {
                BoardInfo target = board;
                ok = await Task.Run(delegate
                {
                    return Flasher.Flash(
                        target,
                        delegate(int pct) { SetProgress(pct >= 100 ? 90 : (int)(pct * 0.9)); },
                        delegate(string line) { AppendLog(line); },
                        delegate(string stage) { Ui(delegate { lblDetail.Text = stage; }); });
                });
            }
            catch (Exception ex)
            {
                AppendLog("Error: " + ex.Message);
            }

            flashing = false;

            if (ok)
            {
                SetProgress(100);
                SetStatus(
                    "DONE  \u00b7  CIVSWITCHFS-KAIHEN",
                    "Join Wi-Fi SWITCH2  \u00b7  password 12345678  \u00b7  http://192.168.4.1",
                    Green);
                AppendLog("SUCCESS: board flashed and restarted.");
                btnFlash.Text = "FLASH AGAIN";
                btnFlash.Enabled = true;
                btnFlash.Select();
            }
            else
            {
                SetStatus(
                    "FLASH FAILED",
                    "Check the log, then reconnect the board.",
                    Red);
                AppendLog("FAILED.");
                btnFlash.Text = "WAITING FOR BOARD";
                btnFlash.Enabled = false;
                board = null;
                scanTimer.Start();
            }
        }

        private void SetStatus(string title, string detail, Color color)
        {
            Ui(delegate
            {
                lblStatus.Text = title;
                lblDetail.Text = detail;
                dot.BackColor = color;
            });
        }

        private void SetProgress(int pct)
        {
            Ui(delegate
            {
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                int width = (int)Math.Round(progressTrack.Width * (pct / 100.0));
                progressFill.Width = width;
                if (width > 0)
                {
                    progressFill.Region = RoundedRegion(
                        new Rectangle(0, 0, width, progressFill.Height),
                        Math.Min(4, width / 2));
                }
            });
        }

        private void AppendLog(string text)
        {
            if (text == null)
            {
                return;
            }

            Ui(delegate
            {
                string current = logLabel.Text;
                if (current.Length > 40000)
                {
                    current = current.Substring(current.Length - 20000);
                }
                logLabel.Text = current + text.Replace("\0", "") + "\r\n";
                logPanel.PerformLayout();
                logPanel.AutoScrollPosition = new Point(0, logPanel.VerticalScroll.Maximum);
            });
        }

        private void Ui(Action action)
        {
            if (action == null || IsDisposed)
            {
                return;
            }

            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke(action);
                }
                else
                {
                    action();
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}


























