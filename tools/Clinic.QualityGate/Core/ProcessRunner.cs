using System.Diagnostics;
using System.Text;

namespace Clinic.QualityGate.Core;

public sealed record ProcessResult(
    string FileName,
    IReadOnlyList<string> Arguments,
    int ExitCode,
    string StdOut,
    string StdErr,
    TimeSpan Duration,
    bool TimedOut)
{
    public string Output => string.IsNullOrEmpty(StdErr) ? StdOut : $"{StdOut}\n{StdErr}";
    public bool Ok => ExitCode == 0 && !TimedOut;
    public string CommandLine => $"{FileName} {string.Join(' ', Arguments)}";
}

/// <summary>外部命令执行器：统一超时、UTF-8 输出与进程树回收。</summary>
public sealed class ProcessRunner
{
    public ProcessResult Run(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        int timeoutSeconds,
        Action<string>? onLine = null)
    {
        var args = arguments.ToList();
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var gate = new object();
        var stopwatch = Stopwatch.StartNew();

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (gate) stdout.AppendLine(e.Data);
            onLine?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (gate) stderr.AppendLine(e.Data);
            onLine?.Invoke(e.Data);
        };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new ProcessResult(fileName, args, -1, string.Empty, ex.Message, stopwatch.Elapsed, false);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var exited = process.WaitForExit(Math.Max(1, timeoutSeconds) * 1000);
        if (!exited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // 进程可能已自行退出，忽略。
            }
            process.WaitForExit(5000);
        }

        // 确保异步输出流已冲刷完毕
        try
        {
            process.WaitForExit();
        }
        catch
        {
            // ignore
        }

        stopwatch.Stop();
        string outText, errText;
        lock (gate)
        {
            outText = stdout.ToString();
            errText = stderr.ToString();
        }

        return new ProcessResult(
            fileName,
            args,
            exited ? process.ExitCode : -1,
            outText,
            errText,
            stopwatch.Elapsed,
            !exited);
    }
}
