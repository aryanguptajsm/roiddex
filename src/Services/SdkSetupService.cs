using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;

namespace Roiddex.Services
{
    public sealed class SetupOutcome
    {
        public bool Success { get; set; }
        public string PackageName { get; set; }
        public string Message { get; set; }
    }

    public static class SdkSetupService
    {
        private const string RepoManifestUrl = "https://dl.google.com/android/repository/repository2-3.xml";
        private const string FallbackCmdToolsUrl = "https://dl.google.com/android/repository/commandlinetools-win-11076708_latest.zip";

        public static string GetRecommendedImagePackage(SdkEnvironment sdk, bool liteMode)
        {
            string api = "android-35";
            if (sdk != null && !string.IsNullOrEmpty(sdk.SdkRoot))
            {
                string platformsDir = Path.Combine(sdk.SdkRoot, "platforms");
                if (Directory.Exists(platformsDir))
                {
                    if (Directory.Exists(Path.Combine(platformsDir, "android-35"))) api = "android-35";
                    else if (Directory.Exists(Path.Combine(platformsDir, "android-34"))) api = "android-34";
                }
            }
            string tag = liteMode ? "default" : "google_apis_playstore";
            return "system-images;" + api + ";" + tag + ";x86_64";
        }

        public static string FindJavaHome()
        {
            string[] candidates = new string[]
            {
                Environment.GetEnvironmentVariable("JAVA_HOME"),
                @"C:\Program Files\Android\Android Studio\jbr",
                @"C:\Program Files\Android\Android Studio\jre"
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string dir = candidates[i];
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "bin", "java.exe")))
                {
                    return dir;
                }
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string binDir = parts[i].Trim();
                if (string.IsNullOrEmpty(binDir)) continue;
                try
                {
                    string javaExe = Path.Combine(binDir, "java.exe");
                    if (File.Exists(javaExe))
                    {
                        DirectoryInfo parent = Directory.GetParent(binDir);
                        if (parent != null) return parent.FullName;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        public static string ResolveCmdlineToolsZipUrl(Action<string> log)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                using (WebClient client = new WebClient())
                {
                    string xml = client.DownloadString(RepoManifestUrl);
                    MatchCollection matches = Regex.Matches(xml, @"commandlinetools-win-(\d+)_latest\.zip", RegexOptions.IgnoreCase);
                    long bestBuild = -1;
                    string bestFile = null;
                    for (int i = 0; i < matches.Count; i++)
                    {
                        long num;
                        if (long.TryParse(matches[i].Groups[1].Value, out num) && num > bestBuild)
                        {
                            bestBuild = num;
                            bestFile = matches[i].Value;
                        }
                    }
                    if (!string.IsNullOrEmpty(bestFile))
                    {
                        return "https://dl.google.com/android/repository/" + bestFile;
                    }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("Could not query latest repository manifest (" + ex.Message + "); using fallback URL.");
            }
            return FallbackCmdToolsUrl;
        }

        public static bool EnsureCommandLineTools(string sdkRoot, Action<string> log, out string sdkManagerBat, out string error)
        {
            sdkManagerBat = Path.Combine(sdkRoot, "cmdline-tools", "latest", "bin", "sdkmanager.bat");
            error = null;
            if (File.Exists(sdkManagerBat)) return true;

            string tempZip = Path.Combine(Path.GetTempPath(), "roiddex_cmdtools_" + Guid.NewGuid().ToString("N") + ".zip");
            string tempExtract = Path.Combine(Path.GetTempPath(), "roiddex_cmdtools_ext_" + Guid.NewGuid().ToString("N"));
            try
            {
                string url = ResolveCmdlineToolsZipUrl(log);
                if (log != null) log("Downloading Android command-line tools from " + url + " ...");

                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                using (WebClient client = new WebClient())
                {
                    client.DownloadFile(url, tempZip);
                }

                if (log != null) log("Extracting command-line tools...");
                ZipFile.ExtractToDirectory(tempZip, tempExtract);

                string extractedInner = Path.Combine(tempExtract, "cmdline-tools");
                if (!Directory.Exists(extractedInner))
                {
                    extractedInner = tempExtract;
                }

                string latestDir = Path.Combine(sdkRoot, "cmdline-tools", "latest");
                if (Directory.Exists(latestDir)) Directory.Delete(latestDir, true);
                Directory.CreateDirectory(Path.GetDirectoryName(latestDir));
                CopyDirectory(extractedInner, latestDir);

                if (!File.Exists(sdkManagerBat))
                {
                    error = "sdkmanager.bat was not found after extracting command-line tools.";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "Failed to download/extract command-line tools: " + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
            }
        }

        public static SetupOutcome InstallSystemImage(SdkEnvironment sdk, bool liteMode, Action<string> log)
        {
            SetupOutcome outcome = new SetupOutcome();
            if (sdk == null || string.IsNullOrEmpty(sdk.SdkRoot))
            {
                outcome.Success = false;
                outcome.Message = "Android SDK folder not found.";
                return outcome;
            }

            string javaHome = FindJavaHome();
            if (string.IsNullOrEmpty(javaHome))
            {
                outcome.Success = false;
                outcome.Message = "Java (JDK/JBR) not found. Install via Android Studio SDK Manager instead.";
                return outcome;
            }

            string sdkManagerBat;
            string cmdErr;
            if (!EnsureCommandLineTools(sdk.SdkRoot, log, out sdkManagerBat, out cmdErr))
            {
                outcome.Success = false;
                outcome.Message = cmdErr;
                return outcome;
            }

            string pkg = GetRecommendedImagePackage(sdk, liteMode);
            outcome.PackageName = pkg;

            if (log != null) log("Accepting Android SDK licenses...");
            RunSdkManager(sdkManagerBat, sdk.SdkRoot, javaHome, "--sdk_root=\"" + sdk.SdkRoot + "\" --licenses", true, log);

            if (log != null) log("Installing system image package: " + pkg + " (this may take a few minutes)...");
            int exitCode = RunSdkManager(sdkManagerBat, sdk.SdkRoot, javaHome, "--sdk_root=\"" + sdk.SdkRoot + "\" \"" + pkg + "\"", true, log);

            if (exitCode == 0)
            {
                outcome.Success = true;
                outcome.Message = "Installed " + pkg + " successfully.";
            }
            else
            {
                outcome.Success = false;
                outcome.Message = "sdkmanager exited with code " + exitCode + " while installing " + pkg + ".";
            }
            return outcome;
        }

        private static int RunSdkManager(string sdkManagerBat, string sdkRoot, string javaHome, string args, bool autoYes, Action<string> log)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "cmd.exe";
            psi.Arguments = "/c \"\"" + sdkManagerBat + "\" " + args + "\"";
            psi.WorkingDirectory = sdkRoot;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = autoYes;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.EnvironmentVariables["JAVA_HOME"] = javaHome;
            psi.EnvironmentVariables["ANDROID_SDK_ROOT"] = sdkRoot;

            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (!string.IsNullOrEmpty(e.Data) && log != null) log("[sdk] " + e.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (!string.IsNullOrEmpty(e.Data) && log != null) log("[sdk:err] " + e.Data);
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (autoYes)
                {
                    for (int i = 0; i < 30; i++)
                    {
                        try { p.StandardInput.WriteLine("y"); } catch { break; }
                    }
                    try { p.StandardInput.Close(); } catch { }
                }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        private static void CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            string[] files = Directory.GetFiles(sourceDir);
            for (int i = 0; i < files.Length; i++)
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(files[i]));
                File.Copy(files[i], dest, true);
            }
            string[] dirs = Directory.GetDirectories(sourceDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string destSub = Path.Combine(targetDir, Path.GetFileName(dirs[i]));
                CopyDirectory(dirs[i], destSub);
            }
        }
    }
}
