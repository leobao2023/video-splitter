using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace VideoSplitterTool
{
    public sealed class VideoProbeResult
    {
        public double DurationSeconds;
        public int Width;
        public int Height;
        public bool IsValid;
        public string ErrorMessage;
    }

    public sealed class SplitJobOptions
    {
        public double SegmentSeconds;
        public bool PreciseReencode;
        public bool UseGpuWhenAvailable;
        public bool KeepShortTail;
        public int StartNumber;
        public string OutputDirectory;
    }

    public sealed class SplitJobOutcome
    {
        public bool Success;
        public bool Cancelled;
        public int GeneratedCount;
        public int NextStartNumber;
        public string OutputDirectory;
        public string UsedEncoder;
        public string ErrorMessage;
    }

    public static class FfmpegEngine
    {
        private static readonly HashSet<string> SupportedExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mov", ".mkv", ".avi", ".webm", ".wmv", ".flv",
            ".ts", ".mts", ".m2ts", ".m4v", ".mpg", ".mpeg", ".3gp", ".vob"
        };

        public static string FfmpegPath { get; private set; }
        public static string FfprobePath { get; private set; }
        public static bool NvencAvailable { get; private set; }

        public static bool IsSupportedVideoFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            return !string.IsNullOrEmpty(ext) && SupportedExts.Contains(ext);
        }

        public static void InitializeEnvironment()
        {
            FfmpegPath = LocateBinary("ffmpeg.exe");
            FfprobePath = LocateBinary("ffprobe.exe");
            NvencAvailable = CheckNvencSupport();
        }

        private static string LocateBinary(string exeName)
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exeName);
            if (File.Exists(local)) return local;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string folder in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                try
                {
                    string candidate = Path.Combine(folder.Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }

            List<string> commonRoots = new List<string>
            {
                @"C:\ffmpeg\bin",
                @"C:\Program Files\ffmpeg\bin",
                @"D:\ffmpeg\bin",
                @"C:\ProgramData\chocolatey\bin"
            };
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                commonRoots.Add(Path.Combine(localAppData, @"Microsoft\WinGet\Links"));
            }
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                commonRoots.Add(Path.Combine(userProfile, @"scoop\shims"));
            }
            foreach (string root in commonRoots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                string candidate = Path.Combine(root, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private static bool CheckNvencSupport()
        {
            if (string.IsNullOrEmpty(FfmpegPath)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = FfmpegPath,
                    Arguments = "-nostdin -hide_banner -loglevel error -f lavfi -i color=c=black:s=320x240:d=0.2 -c:v h264_nvenc -f null -",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using (Process proc = Process.Start(psi))
                {
                    proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit(4000);
                    return proc.HasExited && proc.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static VideoProbeResult ProbeVideo(string filePath)
        {
            VideoProbeResult info = new VideoProbeResult();
            if (string.IsNullOrEmpty(FfprobePath) || !File.Exists(filePath))
            {
                info.ErrorMessage = "未找到 ffprobe 或视频文件不存在";
                return info;
            }

            try
            {
                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "-v error -select_streams v:0 -show_entries stream=width,height -show_entries format=duration -of default=noprint_wrappers=1 \"{0}\"",
                    filePath);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = FfprobePath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (Process proc = Process.Start(psi))
                {
                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(8000);

                    foreach (string rawLine in stdout.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = rawLine.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = rawLine.Substring(0, eq).Trim();
                        string v = rawLine.Substring(eq + 1).Trim();

                        if (string.Equals(k, "width", StringComparison.OrdinalIgnoreCase))
                        {
                            int w;
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) info.Width = w;
                        }
                        else if (string.Equals(k, "height", StringComparison.OrdinalIgnoreCase))
                        {
                            int h;
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) info.Height = h;
                        }
                        else if (string.Equals(k, "duration", StringComparison.OrdinalIgnoreCase))
                        {
                            double d;
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0)
                            {
                                info.DurationSeconds = d;
                            }
                        }
                    }

                    if (info.DurationSeconds > 0 || info.Width > 0)
                    {
                        info.IsValid = true;
                    }
                    else
                    {
                        info.ErrorMessage = string.IsNullOrWhiteSpace(stderr) ? "无法识别视频时长" : stderr.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                info.ErrorMessage = ex.Message;
            }
            return info;
        }

        public static int EstimateSegmentCount(double durationSec, double segSec, bool keepShortTail)
        {
            if (segSec <= 0 || durationSec <= 0) return 0;
            int full = (int)Math.Floor((durationSec + 0.001) / segSec);
            double rem = durationSec - (full * segSec);
            if (!keepShortTail)
            {
                return full;
            }
            if (full == 0)
            {
                return durationSec > 0.02 ? 1 : 0;
            }
            return rem >= 0.20 ? full + 1 : full;
        }

        public static string CreateUniqueCleanFolder(string parentDir, string desiredName)
        {
            string safeName = SanitizeFolderName(desiredName);
            string candidate = Path.Combine(parentDir, safeName);
            if (!Directory.Exists(candidate))
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            if (!Directory.EnumerateFileSystemEntries(candidate).Any())
            {
                return candidate;
            }
            int idx = 2;
            while (true)
            {
                string next = Path.Combine(parentDir, string.Format(CultureInfo.InvariantCulture, "{0}_{1}", safeName, idx));
                if (!Directory.Exists(next))
                {
                    Directory.CreateDirectory(next);
                    return next;
                }
                if (!Directory.EnumerateFileSystemEntries(next).Any())
                {
                    return next;
                }
                idx++;
            }
        }

        private static string SanitizeFolderName(string raw)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            string cleaned = sb.ToString().Trim().TrimEnd('.');
            return string.IsNullOrEmpty(cleaned) ? "视频切片" : cleaned;
        }

        public static SplitJobOutcome SplitSingleVideo(
            string inputVideo,
            double probedDuration,
            SplitJobOptions opts,
            Action<double> onProgressRatio,
            Func<bool> isCancelled,
            Action<Process> registerActiveProcess)
        {
            SplitJobOutcome outcome = new SplitJobOutcome();
            outcome.OutputDirectory = opts.OutputDirectory;
            Directory.CreateDirectory(opts.OutputDirectory);

            int expectedFull = probedDuration > 0 ? (int)Math.Floor((probedDuration + 0.001) / opts.SegmentSeconds) : 0;
            if (!opts.KeepShortTail && probedDuration > 0 && expectedFull == 0)
            {
                outcome.Success = true;
                outcome.GeneratedCount = 0;
                outcome.NextStartNumber = opts.StartNumber;
                outcome.UsedEncoder = "已跳过(总时长小于单段秒数)";
                return outcome;
            }

            double trimLimit = 0;
            if (probedDuration > 0)
            {
                if (!opts.KeepShortTail && expectedFull > 0)
                {
                    trimLimit = expectedFull * opts.SegmentSeconds;
                }
                else if (opts.KeepShortTail && expectedFull > 0)
                {
                    double rem = probedDuration - (expectedFull * opts.SegmentSeconds);
                    if (rem > 0 && rem < 0.20)
                    {
                        trimLimit = expectedFull * opts.SegmentSeconds;
                    }
                }
            }

            double effectiveDuration = trimLimit > 0 ? trimLimit : (probedDuration > 0 ? probedDuration : opts.SegmentSeconds);
            string outExt = opts.PreciseReencode ? ".mp4" : NormalizeCopyExtension(Path.GetExtension(inputVideo));

            HashSet<string> existingBefore = new HashSet<string>(
                Directory.GetFiles(opts.OutputDirectory),
                StringComparer.OrdinalIgnoreCase);

            bool tryNvenc = opts.PreciseReencode && opts.UseGpuWhenAvailable && NvencAvailable;
            if (tryNvenc)
            {
                string nvArgs = BuildFfmpegArguments(inputVideo, opts.SegmentSeconds, opts.StartNumber, trimLimit, "nvenc", outExt);
                string nvErr;
                bool nvCancelled;
                bool ok = RunFfmpegProcess(nvArgs, opts.OutputDirectory, effectiveDuration, onProgressRatio, isCancelled, registerActiveProcess, out nvErr, out nvCancelled);
                if (nvCancelled)
                {
                    CleanupNewFiles(opts.OutputDirectory, existingBefore);
                    outcome.Cancelled = true;
                    return outcome;
                }
                if (ok)
                {
                    outcome.UsedEncoder = "GPU (NVENC)";
                    FinalizeSegments(opts, expectedFull, existingBefore, outcome);
                    return outcome;
                }
                CleanupNewFiles(opts.OutputDirectory, existingBefore);
            }

            string modeKey = opts.PreciseReencode ? "cpu" : "copy";
            string mainArgs = BuildFfmpegArguments(inputVideo, opts.SegmentSeconds, opts.StartNumber, trimLimit, modeKey, outExt);
            string errText;
            bool wasCancelled;
            bool mainOk = RunFfmpegProcess(mainArgs, opts.OutputDirectory, effectiveDuration, onProgressRatio, isCancelled, registerActiveProcess, out errText, out wasCancelled);
            if (wasCancelled)
            {
                CleanupNewFiles(opts.OutputDirectory, existingBefore);
                outcome.Cancelled = true;
                return outcome;
            }
            if (!mainOk)
            {
                outcome.Success = false;
                outcome.ErrorMessage = string.IsNullOrWhiteSpace(errText) ? "FFmpeg 切分失败" : errText;
                return outcome;
            }

            outcome.UsedEncoder = opts.PreciseReencode ? "CPU (x264)" : "无损流复制";
            FinalizeSegments(opts, expectedFull, existingBefore, outcome);
            return outcome;
        }

        private static string NormalizeCopyExtension(string srcExt)
        {
            if (string.IsNullOrWhiteSpace(srcExt)) return ".mp4";
            return srcExt.ToLowerInvariant();
        }

        private static string BuildFfmpegArguments(
            string inputVideo,
            double segSeconds,
            int startNum,
            double trimSeconds,
            string encoderMode,
            string outExt)
        {
            string segStr = segSeconds.ToString("0.######", CultureInfo.InvariantCulture);
            StringBuilder sb = new StringBuilder();
            sb.Append("-nostdin -y -hide_banner -loglevel error -progress pipe:1 -nostats ");
            sb.AppendFormat(CultureInfo.InvariantCulture, "-i \"{0}\" ", inputVideo);

            if (trimSeconds > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "-t {0} ", trimSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            }

            sb.Append("-map 0:v:0 -map 0:a:0? ");

            if (encoderMode == "nvenc")
            {
                sb.Append("-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p\" ");
                sb.Append("-c:v h264_nvenc -preset p5 -cq 19 -forced-idr 1 ");
                sb.AppendFormat(CultureInfo.InvariantCulture, "-force_key_frames \"expr:gte(t,n_forced*{0})\" ", segStr);
                sb.Append("-c:a aac -b:a 192k ");
            }
            else if (encoderMode == "cpu")
            {
                sb.Append("-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p\" ");
                sb.Append("-c:v libx264 -preset veryfast -crf 19 ");
                sb.AppendFormat(CultureInfo.InvariantCulture, "-force_key_frames \"expr:gte(t,n_forced*{0})\" ", segStr);
                sb.Append("-c:a aac -b:a 192k ");
            }
            else
            {
                sb.Append("-c copy ");
            }

            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "-f segment -segment_time {0} -segment_time_delta 0.05 -reset_timestamps 1 -segment_start_number {1} \"%02d{2}\"",
                segStr,
                startNum,
                outExt);

            return sb.ToString();
        }

        private static bool RunFfmpegProcess(
            string arguments,
            string workingDir,
            double totalDuration,
            Action<double> onProgressRatio,
            Func<bool> isCancelled,
            Action<Process> registerActiveProcess,
            out string errorOutput,
            out bool cancelled)
        {
            StringBuilder errBuf = new StringBuilder();
            cancelled = false;

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = FfmpegPath,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.OutputDataReceived += (s, e) =>
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    if (e.Data.StartsWith("out_time_us=", StringComparison.Ordinal))
                    {
                        long us;
                        if (long.TryParse(e.Data.Substring(12).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out us) && us >= 0 && totalDuration > 0)
                        {
                            double ratio = (us / 1000000.0) / totalDuration;
                            if (ratio > 0.995) ratio = 0.995;
                            if (onProgressRatio != null) onProgressRatio(ratio);
                        }
                    }
                    else if (e.Data.StartsWith("progress=end", StringComparison.Ordinal))
                    {
                        if (onProgressRatio != null) onProgressRatio(1.0);
                    }
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        lock (errBuf)
                        {
                            if (errBuf.Length < 4000) errBuf.AppendLine(e.Data);
                        }
                    }
                };

                proc.Start();
                if (registerActiveProcess != null) registerActiveProcess(proc);
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                while (!proc.WaitForExit(150))
                {
                    if (isCancelled != null && isCancelled())
                    {
                        cancelled = true;
                        TryTerminate(proc);
                        break;
                    }
                }
                proc.WaitForExit();
                if (registerActiveProcess != null) registerActiveProcess(null);

                if (cancelled || (isCancelled != null && isCancelled()))
                {
                    cancelled = true;
                    errorOutput = string.Empty;
                    return false;
                }

                lock (errBuf)
                {
                    errorOutput = errBuf.ToString().Trim();
                }
                return proc.ExitCode == 0;
            }
        }

        private static void TryTerminate(Process proc)
        {
            try
            {
                if (proc != null && !proc.HasExited) proc.Kill();
            }
            catch { }
        }

        private static void CleanupNewFiles(string dir, HashSet<string> existingBefore)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (!existingBefore.Contains(f))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
        }

        private static void FinalizeSegments(
            SplitJobOptions opts,
            int expectedFullCount,
            HashSet<string> existingBefore,
            SplitJobOutcome outcome)
        {
            List<string> created = Directory.GetFiles(opts.OutputDirectory)
                .Where(f => !existingBefore.Contains(f))
                .OrderBy(f => ExtractLeadingNumber(Path.GetFileNameWithoutExtension(f)))
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!opts.KeepShortTail && expectedFullCount > 0 && created.Count > expectedFullCount)
            {
                for (int i = expectedFullCount; i < created.Count; i++)
                {
                    try { File.Delete(created[i]); } catch { }
                }
                created = created.Take(expectedFullCount).ToList();
            }
            else if (created.Count > 1)
            {
                string lastFile = created[created.Count - 1];
                VideoProbeResult tailProbe = ProbeVideo(lastFile);
                if (tailProbe.IsValid && tailProbe.DurationSeconds > 0 && tailProbe.DurationSeconds < 0.18)
                {
                    try
                    {
                        File.Delete(lastFile);
                        created.RemoveAt(created.Count - 1);
                    }
                    catch { }
                }
            }

            outcome.Success = true;
            outcome.GeneratedCount = created.Count;
            outcome.NextStartNumber = opts.StartNumber + created.Count;
        }

        private static int ExtractLeadingNumber(string stem)
        {
            int val;
            if (int.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return val;
            }
            return int.MaxValue;
        }
    }
}
