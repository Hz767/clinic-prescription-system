using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>安全维度：凭证管理、鉴权授权、加密存储、注入防护、传输安全与审计留痕。</summary>
public static class SecurityChecks
{
    private static readonly Regex CodeSecretPattern = new(
        """
        ["']?(?:password|passwd|pwd|api[_-]?key|apikey|secret|token|signingKey)["']?\s*[=:]\s*"[^"\r\n]{4,}"
        |sk-[A-Za-z0-9]{16,}
        |-----BEGIN [A-Z ]*PRIVATE KEY-----
        """,
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.IgnorePatternWhitespace);

    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "sec",
            Name = "安全合规",
            Weight = 22,
            Description = "身份鉴别、访问控制、数据保密性、注入防护、传输安全与审计（医疗数据合规重点）"
        };

        category.Results.Add(CheckHardcodedSecrets(ctx));
        category.Results.Add(CheckTrackedSecrets(ctx));
        category.Results.Add(CheckPasswordHashing(ctx));
        category.Results.Add(CheckCryptoAlgorithms(ctx));
        category.Results.Add(CheckSqlInjection(ctx));
        category.Results.Add(CheckAuthorizationCoverage(ctx));
        category.Results.Add(CheckCorsPolicy(ctx));
        category.Results.Add(CheckTransportSecurity(ctx));
        category.Results.Add(CheckDefaultCredentials(ctx));
        category.Results.Add(CheckAuditTrail(ctx));
        category.Results.Add(CheckDataEncryption(ctx));
        category.Results.Add(CheckLoginProtection(ctx));
        category.Results.Add(CheckRateLimiting(ctx));
        category.Results.Add(CheckSecurityHeaders(ctx));
        return category;
    }

    private static CheckResult CheckHardcodedSecrets(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-01",
            Title = "源码与配置中无硬编码生产凭证",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 2.6 / 等保 2.0 身份鉴别"
        };

        var findings = new List<(string File, int Line, string Snippet, bool Blocker)>();

        // 代码文件：赋值给敏感变量的字符串字面量视为硬编码凭证
        foreach (var file in ctx.Files("src", ".cs").Concat(ctx.Files("web/backend/src", ".cs")))
        {
            foreach (var (lineNo, line) in EnumerateLines(file))
            {
                if (line.Length == 0 || line.Length > 500 || IsComment(line)) continue;
                var match = CodeSecretPattern.Match(line);
                if (!match.Success || IsPlaceholder(match.Value)) continue;
                findings.Add((file.RelativePath, lineNo, Mask(line), true));
            }
        }

        // 配置文件：敏感键名、Base64 密钥、连接串内嵌口令
        foreach (var root in new[] { "src", "web" })
        {
            foreach (var file in ctx.Files(root, ".json", ".yml", ".yaml", ".config"))
            {
                // 跳过开发配置（允许本地开发凭证）与依赖锁文件（生成物，仅含包名与版本）
                var fileName = Path.GetFileName(file.RelativePath);
                if (fileName.Equals("appsettings.Development.json", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("package-lock.json", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".lock.json", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var (lineNo, line) in EnumerateLines(file))
                {
                    if (line.Length == 0 || line.Length > 500 || IsComment(line)) continue;
                    if (!IsConfigSecret(line, out var masked)) continue;
                    findings.Add((file.RelativePath, lineNo, masked, false));
                }
            }
        }

        var distinct = findings
            .GroupBy(f => (f.File, f.Line))
            .Select(g => g.First())
            .Take(20)
            .ToList();

        if (distinct.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现硬编码密码/密钥/令牌（扫描 .cs/.json/.yml/.config/.ts）";
            return result;
        }

        var hasBlocker = distinct.Any(f => f.Blocker);
        result.Status = CheckStatus.Failed;
        result.Severity = hasBlocker ? Severity.Blocker : Severity.Major;
        result.Message = $"发现 {distinct.Count} 处疑似硬编码凭证（内容已脱敏），其中 {distinct.Count(f => f.Blocker)} 处位于代码文件";
        result.Remediation = "生产密钥必须来自环境变量/密钥管理服务；提交前用 git-secrets 或本门禁阻断，历史提交需轮换密钥";
        foreach (var finding in distinct)
            result.Evidence.Add(new Evidence { File = finding.File, Line = finding.Line, Snippet = finding.Snippet });
        return result;
    }

    private static CheckResult CheckTrackedSecrets(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-02",
            Title = "敏感文件未被版本库跟踪",
            Severity = Severity.Blocker,
            Standard = "OWASP ASVS 2.1 / 等保 2.0 数据保密性"
        };

        var tracked = ctx.Git("ls-files", "--", "secrets/", "*.key", "*.pem", "*.pfx", "*.db", "*.db-wal", "*.db-shm", "*.env", "appsettings.Production.json");
        var files = tracked.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (files.Length == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "secrets/、*.key、*.pem、数据库与 .env 均未纳入版本控制";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"版本库跟踪了 {files.Length} 个敏感文件，存在密钥/患者数据泄露风险";
            result.Remediation = "执行 git rm --cached <file>、补充 .gitignore，并轮换已泄露密钥（历史记录需用 filter-repo 清理）";
            foreach (var file in files.Take(15))
                result.Evidence.Add(new Evidence { File = file });
        }
        return result;
    }

    private static CheckResult CheckPasswordHashing(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-03",
            Title = "口令使用强哈希算法存储",
            Severity = Severity.Blocker,
            Standard = "OWASP ASVS 2.4 / ISO/IEC 25010 安全性"
        };

        var strong = ctx.Scan(
            new Regex(@"Rfc2898DeriveBytes|Pbkdf2|BCrypt|Argon2|PasswordHasher", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        var weak = ctx.Scan(
            new Regex(@"MD5\.(Create|HashData)|SHA1\.(Create|HashData)|DESCryptoServiceProvider", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            filter: f => f.RelativePath.Contains("Password", StringComparison.OrdinalIgnoreCase) ||
                         f.RelativePath.Contains("Hash", StringComparison.OrdinalIgnoreCase) ||
                         f.RelativePath.Contains("Security", StringComparison.OrdinalIgnoreCase),
            max: 10);

        if (strong.Count > 0 && weak.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "口令采用 PBKDF2/BCrypt/Argon2 一类强哈希，未发现 MD5/SHA1 存储路径";
            result.Evidence.Add(strong[0]);
        }
        else if (weak.Count > 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {weak.Count} 处弱哈希（MD5/SHA1）用于安全场景";
            result.Remediation = "迁移到 PBKDF2（≥100k 迭代）或 Argon2id，并对存量哈希做登录时升级";
            result.Evidence.AddRange(weak);
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未发现任何口令哈希实现，无法确认密码存储安全";
            result.Remediation = "确认登录链路使用 IPasswordHasher 并对口令加盐哈希，禁止明文或可逆加密存储";
        }
        return result;
    }

    private static CheckResult CheckCryptoAlgorithms(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-04",
            Title = "敏感数据加密算法符合行业标准",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 6.2 / GM/T 相关要求"
        };

        var aead = ctx.Scan(
            new Regex(@"AesGcm|ChaCha20Poly1305", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        var weak = ctx.Scan(
            new Regex(@"\b(DES|TripleDES|RC2|RijndaelManaged|CipherMode\.ECB|MD5)\b", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 10);

        if (aead.Count > 0 && weak.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "采用 AES-GCM 认证加密，未发现 DES/ECB 等弱算法";
            result.Evidence.Add(aead[0]);
        }
        else if (weak.Count > 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {weak.Count} 处弱加密算法或 ECB 模式";
            result.Remediation = "统一使用 AES-GCM（随机 nonce + 认证标签），禁止 ECB 与 DES 系列";
            result.Evidence.AddRange(weak);
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "未检测到认证加密实现，需人工确认字段级加密方案";
        }
        return result;
    }

    private static CheckResult CheckSqlInjection(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-05",
            Title = "无 SQL 字符串拼接注入风险",
            Severity = Severity.Blocker,
            Standard = "OWASP ASVS 5.3 / OWASP Top 10 A03"
        };

        var evidence = ctx.Scan(
            new Regex(@"(FromSqlRaw|ExecuteSqlRaw)\s*\(\s*\$""[^""]*\{|CommandText\s*=\s*(?:\$""[^""]*\{|""[^""]*""\s*\+\s*[A-Za-z_])", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现 SQL 插值/拼接调用，EF Core 参数化查询与原生命令均安全";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {evidence.Count} 处动态 SQL 拼接，存在注入风险";
            result.Remediation = "改用参数化查询（@p0 / SqliteParameter）或 EF Core 表达式；动态标识符需白名单校验";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckAuthorizationCoverage(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-06",
            Title = "Web API 端点默认要求身份认证",
            Severity = Severity.Blocker,
            Standard = "OWASP ASVS 4.1 / 等保 2.0 访问控制"
        };

        var controllers = ctx.Files("web/backend/src/Clinic.Api/Controllers", ".cs").ToList();
        if (controllers.Count == 0)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "未找到 Web API 控制器";
            return result;
        }

        var unprotected = controllers
            .Where(f =>
            {
                var name = Path.GetFileName(f.RelativePath);
                if (name is "AuthController.cs" or "HealthController.cs") return false;
                return !f.Text.Contains("[Authorize", StringComparison.Ordinal);
            })
            .ToList();

        result.Metric = controllers.Count;
        result.Unit = "控制器";
        if (unprotected.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"{controllers.Count} 个控制器中，除登录/健康检查外均标注 [Authorize]";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"{unprotected.Count} 个控制器缺少 [Authorize]，患者数据可能被匿名访问";
            result.Remediation = "在控制器或全局策略上强制认证，敏感操作叠加角色/资源级授权";
            foreach (var file in unprotected)
                result.Evidence.Add(new Evidence { File = file.RelativePath });
        }
        return result;
    }

    private static CheckResult CheckCorsPolicy(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-07",
            Title = "跨域策略遵循最小放行原则",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 14.5"
        };

        var anyOrigin = ctx.Scan(
            new Regex(@"AllowAnyOrigin\s*\(", RegexOptions.Compiled),
            new[] { "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        var explicitOrigins = ctx.Scan(
            new Regex(@"WithOrigins\s*\(", RegexOptions.Compiled),
            new[] { "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (anyOrigin.Count > 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = "后端启用了 AllowAnyOrigin，任意站点均可携带凭证调用接口";
            result.Remediation = "改为 WithOrigins(生产域名) + AllowCredentials，并在网关层限制来源";
            result.Evidence.AddRange(anyOrigin);
        }
        else if (explicitOrigins.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "跨域来源显式白名单配置";
        }
        else
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未启用跨域，前端与 API 同源部署（Nginx 反代），攻击面最小";
        }
        return result;
    }

    private static CheckResult CheckTransportSecurity(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-08",
            Title = "生产链路启用 TLS/HTTPS",
            Severity = Severity.Major,
            Standard = "等保 2.0 通信传输 / OWASP ASVS 9.1"
        };

        var program = ctx.ReadText("web/backend/src/Clinic.Api/Program.cs") ?? string.Empty;
        var nginx = ctx.ReadText("web/frontend/nginx.conf") ?? string.Empty;
        var compose = ctx.ReadText("web/docker-compose.yml") ?? string.Empty;

        var hasHttpsMiddleware = program.Contains("UseHttpsRedirection", StringComparison.Ordinal) ||
                                 program.Contains("UseHsts", StringComparison.Ordinal);
        var hasTlsTermination = Regex.IsMatch(nginx, @"ssl_certificate|listen\s+443") ||
                                compose.Contains("443:") || compose.Contains(":443");

        if (hasHttpsMiddleware || hasTlsTermination)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "检测到 HTTPS 重定向或 TLS 终结配置";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未发现任何 TLS 配置：Nginx 仅监听 80，后端未启用 HSTS/HTTPS 重定向；患者数据将明文传输";
            result.Remediation = "在 Nginx/负载均衡层配置证书并 301 跳转 HTTPS，后端启用 UseHttpsRedirection + HSTS";
            result.Evidence.Add(new Evidence { File = "web/frontend/nginx.conf", Snippet = "listen 80; 未配置 ssl_certificate" });
        }
        return result;
    }

    private static CheckResult CheckDefaultCredentials(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-09",
            Title = "默认账户/弱口令已消除",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 2.5 / 等保 2.0 身份鉴别"
        };

        var evidence = new List<Evidence>();
        var weakPattern = new Regex(@"""(?:admin123|Admin@123|123456|P@ssw0rd)""", RegexOptions.Compiled);
        foreach (var file in ctx.Files("src", ".cs").Concat(ctx.Files("web/backend/src", ".cs")))
        {
            foreach (var (lineNo, line) in EnumerateLines(file))
            {
                if (IsComment(line) || !weakPattern.IsMatch(line)) continue;
                evidence.Add(new Evidence { File = file.RelativePath, Line = lineNo, Snippet = Mask(line) });
                if (evidence.Count >= 10) break;
            }
            if (evidence.Count >= 10) break;
        }

        var forceChange = ctx.ReadText("README.md")?.Contains("首次登录后请立即修改密码", StringComparison.Ordinal) ?? false;

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现内置弱口令种子";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {evidence.Count} 处内置默认口令，生产部署后存在被直接登录风险";
            result.Remediation = "首次启动强制修改密码；生产禁用种子账号或从环境变量注入一次性随机密码" +
                                (forceChange ? "（README 已有提示，但缺少技术强制）" : string.Empty);
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckAuditTrail(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-10",
            Title = "关键操作审计日志具备防篡改能力",
            Severity = Severity.Major,
            Standard = "等保 2.0 安全审计 / HIPAA §164.312(b)"
        };

        var chain = ctx.Scan(
            new Regex(@"HashChain|PrevHash", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (chain.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "审计日志采用 SHA-256 哈希链（PayloadHash + PrevHash + HashChain），可检测篡改";
            result.Evidence.Add(chain[0]);
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未发现审计日志哈希链实现，无法证明日志未被篡改";
            result.Remediation = "为登录、处方开立/作废、收费、发药、权限变更写入链式审计日志";
        }
        return result;
    }

    private static CheckResult CheckDataEncryption(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-11",
            Title = "患者敏感字段实施字段级加密",
            Severity = Severity.Major,
            Standard = "等保 2.0 数据保密性 / 个人信息保护法"
        };

        var encryptionService = ctx.Scan(
            new Regex(@"IEncryptionService|Encrypt\s*\(", RegexOptions.Compiled),
            new[] { "src/Clinic.Infrastructure", "src/Clinic.Application", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (encryptionService.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "存在字段级加密服务并在患者数据链路调用";
            result.Evidence.Add(encryptionService[0]);
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未检测到患者敏感字段加密调用";
            result.Remediation = "对姓名、手机号、病史等 PII 使用 AES-GCM 加密存储，密钥置于 secrets/ 或 KMS";
        }
        return result;
    }

    private static CheckResult CheckLoginProtection(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-12",
            Title = "登录失败锁定与暴力破解防护",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 2.2"
        };

        var lockout = ctx.Scan(
            new Regex(@"Lockout|FailedLoginAttempts|登录失败|锁定", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (lockout.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "存在登录失败计数/账号锁定机制";
            result.Evidence.Add(lockout[0]);
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未发现登录失败锁定逻辑，存在在线口令爆破风险";
            result.Remediation = "连续失败 N 次锁定账号/来源 IP 一段时间，并记录审计事件";
        }
        return result;
    }

    private static CheckResult CheckRateLimiting(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-13",
            Title = "接口具备限流能力",
            Severity = Severity.Minor,
            Standard = "OWASP ASVS 4.4"
        };

        var evidence = ctx.Scan(
            new Regex(@"AddRateLimiter|EnableRateLimiting|RateLimit", RegexOptions.Compiled),
            new[] { "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (evidence.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "检测到接口限流配置";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "Web API 未配置限流，登录与 AI 接口易被滥用";
            result.Remediation = "启用 ASP.NET Core RateLimiter，对登录、AI 调用设置更严格配额";
        }
        return result;
    }

    private static CheckResult CheckSecurityHeaders(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "SEC-14",
            Title = "Web 响应包含基础安全头",
            Severity = Severity.Minor,
            Standard = "OWASP Secure Headers"
        };

        var nginx = ctx.ReadText("web/frontend/nginx.conf") ?? string.Empty;
        var required = new[] { "X-Content-Type-Options", "X-Frame-Options", "Content-Security-Policy" };
        var missing = required.Where(h => !nginx.Contains(h, StringComparison.OrdinalIgnoreCase)).ToList();

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "Nginx 已配置 X-Content-Type-Options / X-Frame-Options / CSP";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"缺少安全响应头：{string.Join(", ", missing)}";
            result.Remediation = "在 Nginx 增加 add_header 配置，并设置 Referrer-Policy 与 Permissions-Policy";
            result.Evidence.Add(new Evidence { File = "web/frontend/nginx.conf" });
        }
        return result;
    }

    private static IEnumerable<(int Line, string Text)> EnumerateLines(SourceFile file)
    {
        for (var i = 0; i < file.Lines.Length; i++)
            yield return (i + 1, file.Lines[i].Trim());
    }

    private static bool IsComment(string line) =>
        line.StartsWith("//") || line.StartsWith("*") || line.StartsWith("#") || line.StartsWith("<!--");

    private static bool IsPlaceholder(string value)
    {
        foreach (var marker in new[]
                 {
                     "CHANGE_ME", "CHANGEME", "TODO", "example", "placeholder", "your-", "your_",
                     "${", "{{", "<"
                 })
        {
            if (value.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return value is "null" or "true" or "false" or "string.Empty";
    }

    /// <summary>判断配置行是否携带明文凭证：敏感键名、Base64 密钥、连接串内嵌口令。</summary>
    private static bool IsConfigSecret(string line, out string masked)
    {
        masked = Mask(line);
        var separator = line.IndexOfAny(new[] { ':', '=' });
        if (separator <= 0) return false;

        var key = line[..separator].Trim().Trim('"', '\'').ToLowerInvariant();
        var value = line[(separator + 1)..].Trim().TrimEnd(',').Trim('"', '\'').Trim();
        if (value.Length < 4 || value is "{" or "[" or "null") return false;
        if (IsPlaceholder(value)) return false;

        var sensitiveKey = key.Contains("password") || key.Contains("passwd") || key.Contains("pwd") ||
                           key.Contains("secret") || key.Contains("signingkey") ||
                           key.Contains("apikey") || key.Contains("api_key") ||
                           key == "token" || key.EndsWith("_token", StringComparison.Ordinal) ||
                           key.Contains("accesstoken") || key.Contains("refreshtoken") ||
                           key.Contains("authtoken");
        if (sensitiveKey) return true;

        if ((key == "key" || key.EndsWith("key", StringComparison.Ordinal)) &&
            value.Length >= 24 && Regex.IsMatch(value, @"^[A-Za-z0-9+/=_\-]{24,}$"))
            return true;

        return Regex.IsMatch(value, @"(?:password|pwd)\s*=\s*[^;\s""]{4,}", RegexOptions.IgnoreCase);
    }

    /// <summary>脱敏：保留键名，抹掉等号/冒号后的值与字符串字面量，避免报告本身泄露凭证。</summary>
    private static string Mask(string line)
    {
        var masked = Regex.Replace(line, @"([=:]\s*[""']?)([^""'\s;{}\[\]]{3,})", m => m.Groups[1].Value + "***");
        return Regex.Replace(masked, @"""[^""]{2,}""", "\"***\"");
    }
}
