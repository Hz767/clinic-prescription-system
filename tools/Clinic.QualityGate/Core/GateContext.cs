using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clinic.QualityGate.Core;

public sealed class GateOptions
{
    public bool Fast { get; set; }
    public bool SkipBuild { get; set; }
    public bool SkipTests { get; set; }
    public bool SkipFrontend { get; set; }
    public bool SkipDeps { get; set; }
    public bool SkipPublish { get; set; }
    public bool OpenReport { get; set; }
    public bool Verbose { get; set; }
    public bool ShowHelp { get; set; }
    public string FailOn { get; set; } = "blocker";
    public string OutputDir { get; set; } = "reports/quality-gate";
    public string? Root { get; set; }

    public static GateOptions Parse(string[] args)
    {
        var options = new GateOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--help":
                case "-h":
                    options.ShowHelp = true;
                    break;
                case "--profile":
                    if (i + 1 < args.Length && args[++i].Equals("fast", StringComparison.OrdinalIgnoreCase))
                        options.Fast = true;
                    break;
                case "--skip-build":
                    options.SkipBuild = true;
                    break;
                case "--skip-tests":
                    options.SkipTests = true;
                    break;
                case "--skip-frontend":
                    options.SkipFrontend = true;
                    break;
                case "--skip-deps":
                    options.SkipDeps = true;
                    break;
                case "--skip-publish":
                    options.SkipPublish = true;
                    break;
                case "--open":
                    options.OpenReport = true;
                    break;
                case "--verbose":
                    options.Verbose = true;
                    break;
                case "--fail-on":
                    if (i + 1 < args.Length) options.FailOn = args[++i].ToLowerInvariant();
                    break;
                case "--output":
                    if (i + 1 < args.Length) options.OutputDir = args[++i];
                    break;
                case "--root":
                    if (i + 1 < args.Length) options.Root = args[++i];
                    break;
                default:
                    break;
            }
        }

        if (options.FailOn is not ("blocker" or "major" or "none"))
            options.FailOn = "blocker";

        if (options.Fast)
        {
            options.SkipBuild = true;
            options.SkipTests = true;
            options.SkipFrontend = true;
            options.SkipDeps = true;
            options.SkipPublish = true;
        }

        return options;
    }

    public static string Usage => """
        用法: dotnet run --project tools/Clinic.QualityGate -- [选项]

        选项:
          --profile fast        仅执行静态检查（不构建、不跑测试），约数秒完成
          --skip-build          跳过 .NET 构建
          --skip-tests          跳过单元/集成测试与覆盖率
          --skip-frontend       跳过前端构建与审计
          --skip-deps           跳过依赖漏洞扫描
          --skip-publish        跳过发布产物验证
          --output <目录>       报告输出目录（默认 reports/quality-gate）
          --fail-on <级别>      CI 退出码阈值: blocker（默认）| major | none
          --open                完成后自动打开 HTML 报告
          --verbose             输出外部命令日志
          --root <目录>         指定仓库根目录（默认自动向上查找 Clinic.sln）
          -h, --help            显示帮助
        """;
}

/// <summary>仓库内已加载的源文件（缓存行号索引）。</summary>
public sealed class SourceFile
{
    public SourceFile(string fullPath, string relativePath, string text)
    {
        FullPath = fullPath;
        RelativePath = relativePath;
        Text = text;
        Lines = text.Split('\n');
    }

    public string FullPath { get; }
    public string RelativePath { get; }
    public string Text { get; }
    public string[] Lines { get; }

    public int LineOf(int charIndex)
    {
        var line = 1;
        var limit = Math.Min(charIndex, Text.Length);
        for (var i = 0; i < limit; i++)
        {
            if (Text[i] == '\n') line++;
        }
        return line;
    }

    public string LineText(int line)
    {
        if (line < 1 || line > Lines.Length) return string.Empty;
        return Lines[line - 1].Trim();
    }
}

/// <summary>门禁运行上下文：路径解析、源码枚举、正则扫描与外部命令。</summary>
public sealed class GateContext
{
    private static readonly HashSet<string> SkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", ".git", ".vs", ".idea", "dist", "secrets", "testresults",
        "backups", "pdf", "testdata", "clinic-test-report", "clinic-delivery-report",
        ".trae-html-share-packages", ".workbuddy", "coverage", "reports", "tools", "packages"
    };

    private readonly Dictionary<string, SourceFile> _fileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<string> _dotnetVersion;

    public GateContext(GateOptions options)
    {
        Options = options;
        Root = FindRoot(options.Root);
        Directory.CreateDirectory(OutputDir);
        Directory.CreateDirectory(ArtifactsDir);

        Runner = new ProcessRunner();
        StartedAt = DateTime.Now;
        _dotnetVersion = new Lazy<string>(() =>
        {
            var result = Runner.Run("dotnet", new[] { "--version" }, Root, 60);
            return result.Ok ? result.StdOut.Trim() : "unknown";
        });

        ProjectVersion = ReadProjectVersion();
        Commit = Git("rev-parse", "--short", "HEAD");
        Branch = Git("rev-parse", "--abbrev-ref", "HEAD");
        Dirty = Git("status", "--porcelain").Length > 0;
    }

    public GateOptions Options { get; }
    public string Root { get; }
    public string OutputDir => Path.Combine(Root, Options.OutputDir.Replace('/', Path.DirectorySeparatorChar));
    public string ArtifactsDir => Path.Combine(OutputDir, "artifacts");
    public ProcessRunner Runner { get; }
    public DateTime StartedAt { get; }
    public string DotnetVersion => _dotnetVersion.Value;
    public string ProjectVersion { get; }
    public string Commit { get; }
    public string Branch { get; }
    public bool Dirty { get; }

    public string NodeVersion { get; set; } = "unknown";
    public string NpmVersion { get; set; } = "unknown";

    /// <summary>主解决方案构建是否成功，供测试步骤决定是否使用 --no-build。</summary>
    public bool MainBuildPassed { get; set; }

    public string MainSolution => Path.Combine(Root, "Clinic.sln");
    public string WebSolution => Path.Combine(Root, "web", "backend", "Clinic.Web.sln");
    public string FrontendDir => Path.Combine(Root, "web", "frontend");

    public void LogLine(string line)
    {
        if (Options.Verbose)
            Console.WriteLine($"    │ {line}");
    }

    public string Relative(string fullPath) =>
        Path.GetRelativePath(Root, fullPath).Replace('\\', '/');

    public bool FileExists(string relativePath) => File.Exists(Path.Combine(Root, relativePath));

    public string? ReadText(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public string? ReadJsonValue(string relativePath, params string[] keys)
    {
        var text = ReadText(relativePath);
        if (string.IsNullOrWhiteSpace(text)) return null;

        try
        {
            using var doc = JsonDocument.Parse(text);
            var node = doc.RootElement;
            foreach (var key in keys)
            {
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(key, out var next))
                    return null;
                node = next;
            }
            return node.ValueKind == JsonValueKind.String ? node.GetString() : node.ToString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string Git(params string[] args)
    {
        var result = Runner.Run("git", args, Root, 60);
        return result.Ok ? result.StdOut.Trim() : string.Empty;
    }

    public ProcessResult RunShell(string command, string workingDirectory, int timeoutSeconds, Action<string>? onLine = null)
    {
        var isWindows = OperatingSystem.IsWindows();
        return isWindows
            ? Runner.Run("cmd.exe", new[] { "/c", command }, workingDirectory, timeoutSeconds, onLine)
            : Runner.Run("/bin/sh", new[] { "-c", command }, workingDirectory, timeoutSeconds, onLine);
    }

    public SourceFile? GetFile(string fullPath)
    {
        var absolute = Path.GetFullPath(fullPath);
        if (_fileCache.TryGetValue(absolute, out var cached)) return cached;

        try
        {
            var info = new FileInfo(absolute);
            if (!info.Exists || info.Length > 4_000_000) return null;

            var text = File.ReadAllText(absolute);
            var file = new SourceFile(absolute, Relative(absolute), text);
            _fileCache[absolute] = file;
            return file;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IEnumerable<SourceFile> Files(string relativeRoot, params string[] extensions)
    {
        var dir = Path.Combine(Root, relativeRoot);
        if (!Directory.Exists(dir)) yield break;
        if (File.Exists(dir)) yield break;

        foreach (var path in EnumerateFilesSafe(dir))
        {
            if (extensions.Length > 0 &&
                !extensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                continue;

            var file = GetFile(path);
            if (file != null) yield return file;
        }
    }

    public IEnumerable<SourceFile> AllProjectFiles()
    {
        foreach (var root in new[] { "src", "tests", Path.Combine("web", "backend", "src") })
        foreach (var file in Files(root, ".csproj"))
            yield return file;
    }

    public List<Evidence> Scan(
        Regex regex,
        IEnumerable<string> roots,
        string[] extensions,
        Func<SourceFile, bool>? filter = null,
        int max = 40,
        Func<string, string>? shaper = null)
    {
        var evidence = new List<Evidence>();
        foreach (var root in roots)
        {
            foreach (var file in Files(root, extensions))
            {
                if (filter != null && !filter(file)) continue;
                foreach (Match match in regex.Matches(file.Text))
                {
                    var line = file.LineOf(match.Index);
                    var snippet = file.LineText(line);
                    if (shaper != null) snippet = shaper(snippet);
                    evidence.Add(new Evidence
                    {
                        File = file.RelativePath,
                        Line = line,
                        Snippet = Trim(snippet, 200)
                    });
                    if (evidence.Count >= max) return evidence;
                }
            }
        }
        return evidence;
    }

    public List<Evidence> ScanFiles(
        IEnumerable<SourceFile> files,
        Regex regex,
        int max = 40,
        Func<string, string>? shaper = null)
    {
        var evidence = new List<Evidence>();
        foreach (var file in files)
        {
            foreach (Match match in regex.Matches(file.Text))
            {
                var line = file.LineOf(match.Index);
                var snippet = file.LineText(line);
                if (shaper != null) snippet = shaper(snippet);
                evidence.Add(new Evidence { File = file.RelativePath, Line = line, Snippet = Trim(snippet, 200) });
                if (evidence.Count >= max) return evidence;
            }
        }
        return evidence;
    }

    public static string Trim(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    private string ReadProjectVersion()
    {
        var props = ReadText("Directory.Build.props");
        if (props == null) return "unknown";
        var match = Regex.Match(props, @"<VersionPrefix>\s*([^<\s]+)\s*</VersionPrefix>");
        return match.Success ? match.Groups[1].Value : "unknown";
    }

    private static string FindRoot(string? hint)
    {
        if (!string.IsNullOrWhiteSpace(hint))
            return Path.GetFullPath(hint);

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Clinic.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }

        return Environment.CurrentDirectory;
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch (IOException)
            {
                files = Array.Empty<string>();
            }
            catch (UnauthorizedAccessException)
            {
                files = Array.Empty<string>();
            }

            foreach (var file in files)
                yield return file;

            string[] dirs;
            try
            {
                dirs = Directory.GetDirectories(current);
            }
            catch (IOException)
            {
                dirs = Array.Empty<string>();
            }
            catch (UnauthorizedAccessException)
            {
                dirs = Array.Empty<string>();
            }

            foreach (var dir in dirs)
            {
                var name = Path.GetFileName(dir);
                if (SkipDirectories.Contains(name)) continue;
                if (name.StartsWith(".git", StringComparison.OrdinalIgnoreCase)) continue;
                stack.Push(dir);
            }
        }
    }
}
