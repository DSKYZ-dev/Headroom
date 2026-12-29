using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32;

namespace Headroom
{
    internal sealed class SignatureInfo
    {
        public bool Checked = false;
        public bool HasCertificate = false;
        public bool TrustVerified = false;
        public bool Invalid = false;
        public bool DeepChecked = false;
        public string Signer = "";
        public string Company = "";
        public string Product = "";
        public string Description = "";
        public string FileVersion = "";
    }

    internal static class SignatureInspector
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint Low;
            public uint High;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public int cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public int cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public int dwUIChoice;
            public int fdwRevocationChecks;
            public int dwUnionChoice;
            public IntPtr pFile;
            public int dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public int dwProvFlags;
            public int dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>Gets the image path with limited query rights. This works for many processes where MainModule fails.</summary>
        public static string GetProcessImagePath(int pid)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
                if (h == IntPtr.Zero) return "";
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref size)) return sb.ToString(0, size);
                return "";
            }
            catch { return ""; }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
        }

        public static void ReadSystemMemory(out ulong totalBytes, out ulong availableBytes, out int loadPercent)
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref m))
            {
                totalBytes = 0; availableBytes = 0; loadPercent = 0;
                return;
            }
            totalBytes = m.ullTotalPhys;
            availableBytes = m.ullAvailPhys;
            loadPercent = (int)m.dwMemoryLoad;
        }

        public static ulong GetUptimeMs()
        {
            return GetTickCount64();
        }

        public static bool ReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
        {
            FILETIME i, k, u;
            if (!GetSystemTimes(out i, out k, out u))
            {
                idle = 0; kernel = 0; user = 0;
                return false;
            }
            idle = (((ulong)i.High) << 32) | i.Low;
            kernel = (((ulong)k.High) << 32) | k.Low;
            user = (((ulong)u.High) << 32) | u.Low;
            return true;
        }

        private static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            if (t.IndexOf('\uFFFD') >= 0) return "";
            if (t.Length > 180) t = t.Substring(0, 180).Trim();
            return t;
        }

        public static string SimpleSignerName(string subject)
        {
            if (string.IsNullOrEmpty(subject)) return "";
            int idx = subject.IndexOf("CN=", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return CleanText(subject);
            string rest = subject.Substring(idx + 3);
            int comma = rest.IndexOf(',');
            if (comma >= 0) rest = rest.Substring(0, comma);
            rest = rest.Trim().Trim('"');
            return CleanText(rest);
        }

        /// <summary>Fast metadata and certificate subject read. Does not validate the trust chain.</summary>
        public static SignatureInfo Quick(string path)
        {
            SignatureInfo info = new SignatureInfo();
            if (string.IsNullOrEmpty(path)) return info;
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                info.Company = CleanText(vi.CompanyName);
                info.Product = CleanText(vi.ProductName);
                info.Description = CleanText(vi.FileDescription);
                info.FileVersion = CleanText(vi.FileVersion);
            }
            catch { }
            try
            {
                if (File.Exists(path))
                {
                    X509Certificate cert = X509Certificate.CreateFromSignedFile(path);
                    if (cert != null)
                    {
                        info.HasCertificate = true;
                        info.Signer = SimpleSignerName(cert.Subject);
                    }
                }
            }
            catch { }
            info.Checked = true;
            return info;
        }

        private static int VerifyTrust(string path)
        {
            IntPtr filePtr = IntPtr.Zero;
            IntPtr dataPtr = IntPtr.Zero;
            try
            {
                WINTRUST_FILE_INFO fileInfo = new WINTRUST_FILE_INFO();
                fileInfo.cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
                fileInfo.pcwszFilePath = path;
                fileInfo.hFile = IntPtr.Zero;
                fileInfo.pgKnownSubject = IntPtr.Zero;
                filePtr = Marshal.AllocHGlobal(fileInfo.cbStruct);
                Marshal.StructureToPtr(fileInfo, filePtr, false);

                WINTRUST_DATA data = new WINTRUST_DATA();
                data.cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA));
                data.dwUIChoice = 2; // WTD_UI_NONE
                data.fdwRevocationChecks = 0; // WTD_REVOKE_NONE
                data.dwUnionChoice = 1; // WTD_CHOICE_FILE
                data.pFile = filePtr;
                data.dwStateAction = 0; // WTD_STATEACTION_VERIFY
                data.dwProvFlags = 0x1000; // WTD_CACHE_ONLY_URL_RETRIEVAL
                data.dwUIContext = 0;
                dataPtr = Marshal.AllocHGlobal(data.cbStruct);
                Marshal.StructureToPtr(data, dataPtr, false);

                int result = WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, dataPtr);
                data.dwStateAction = 1; // WTD_STATEACTION_CLOSE
                Marshal.StructureToPtr(data, dataPtr, false);
                WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, dataPtr);
                return result;
            }
            catch
            {
                return unchecked((int)0x80004005);
            }
            finally
            {
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
            }
        }

        /// <summary>Validates the Authenticode signature with no network revocation lookup.</summary>
        public static void EnsureDeep(SignatureInfo info, string path)
        {
            EnsureDeep(info, path, false);
        }

        /// <summary>Validates embedded signatures. When catalogFallback is true, also checks Windows catalog signatures.</summary>
        public static void EnsureDeep(SignatureInfo info, string path, bool catalogFallback)
        {
            if (info == null || info.DeepChecked || string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            info.DeepChecked = true;
            int hr = VerifyTrust(path);
            if (hr == 0)
            {
                info.TrustVerified = true;
                info.Invalid = false;
                if (!info.HasCertificate)
                {
                    // Trusted by Windows without an embedded certificate.
                    info.HasCertificate = true;
                    if (string.IsNullOrEmpty(info.Signer)) info.Signer = "Verified by Windows";
                }
            }
            else
            {
                info.TrustVerified = false;
                // TRUST_E_NOSIGNATURE, TRUST_E_SUBJECT_FORM_UNKNOWN, TRUST_E_PROVIDER_UNKNOWN mean "no embedded signature".
                bool noSignature = hr == unchecked((int)0x800B0100) || hr == unchecked((int)0x800B0003) || hr == unchecked((int)0x800B0001);
                if (noSignature)
                {
                    info.HasCertificate = false;
                    info.Signer = "";
                    if (catalogFallback)
                    {
                        string subject;
                        if (TryCatalogSignature(path, out subject))
                        {
                            info.HasCertificate = true;
                            info.TrustVerified = true;
                            info.Invalid = false;
                            info.Signer = SimpleSignerName(subject);
                            return;
                        }
                    }
                }
                else if (info.HasCertificate)
                {
                    info.Invalid = true;
                }
                else if (hr == unchecked((int)0x800B0109) || hr == unchecked((int)0x800B010A) || hr == unchecked((int)0x80096010))
                {
                    // Untrusted root / chain / bad digest. Without a certificate this is not a usable signature.
                    info.HasCertificate = false;
                    info.Signer = "";
                }
            }
        }

        private static bool TryCatalogSignature(string path, out string subject)
        {
            subject = "";
            Process proc = null;
            try
            {
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string ps = Path.Combine(win, @"System32\WindowsPowerShell\v1.0\powershell.exe");
                if (!File.Exists(ps)) return false;
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = ps;
                psi.Arguments = "-NoProfile -NonInteractive -Command \"$s = Get-AuthenticodeSignature -LiteralPath $env:HEADROOM_SIG_PATH; if ($s.Status -eq 'Valid' -and $s.SignerCertificate) { [Console]::Out.Write($s.SignerCertificate.Subject) }\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.EnvironmentVariables["HEADROOM_SIG_PATH"] = path;
                proc = Process.Start(psi);
                if (proc == null) return false;
                StringBuilder captured = new StringBuilder();
                proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) captured.AppendLine(e.Data); };
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                if (!proc.WaitForExit(6000))
                {
                    try { proc.Kill(); } catch { }
                    return false;
                }
                proc.WaitForExit();
                string output = captured.ToString().Trim();
                if (output.Length > 5 && output.IndexOf("CN=", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    subject = output;
                    return true;
                }
                return false;
            }
            catch { return false; }
            finally { if (proc != null) { try { proc.Dispose(); } catch { } } }
        }

        public static string TrustState(SignatureInfo info)
        {
            if (info == null) return "unknown";
            if (info.DeepChecked)
            {
                if (info.TrustVerified) return "valid";
                if (info.Invalid) return "invalid";
                return "unsigned";
            }
            if (info.HasCertificate) return "signed";
            return "unsigned";
        }
    }

    internal static class RegistryHelp
    {
        public static string ReadString(RegistryKey root, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return "";
                    object v = k.GetValue(valueName);
                    return v == null ? "" : Convert.ToString(v).Trim();
                }
            }
            catch { return ""; }
        }

        public static string CpuName()
        {
            string name = ReadString(Registry.CurrentUser, @"Hardware\Description\System\CentralProcessor\0", "ProcessorNameString");
            if (string.IsNullOrEmpty(name)) name = ReadString(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
            return name;
        }
    }
}
