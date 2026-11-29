# Web 版改造方案（独立变形体）

> 版本 v1.1（定稿） | 2026-09-19
> 关键决策：React + TypeScript 前端 · PostgreSQL 数据库 · 内网服务器 + Docker 部署 · 存量数据一次性迁移 · 完整 DeepSeek Harness（已确认）
>
> **总原则**：现有 WPF 系统已由 `v1.3.0` 标签归档，**不再被本改造触碰**。Web 系统作为系统的"变形体"，在独立目录 `web/` 内演进、独立部署、独立发版，仅**复用同一套业务内核（Domain + Application + Shared）**。两者互不破坏，可长期并存。

---

## 1. 总体定位

| 维度 | WPF 版（存量，已归档） | Web 版（新建变体） |
|------|------------------------|--------------------|
| 入口 | 桌面客户端（Windows） | 浏览器（零安装，多端访问） |
| 目录 | 仓库根（`src/Clinic.*`） | `web/`（独立子目录） |
| 版本基线 | `v1.3.0` 标签 | `v2.0.0` 起（独立 tag 前缀 `web-v*`） |
| 部署 | 本机运行 | 内网服务器 / 云主机 / Docker |
| 业务内核 | Domain/Application/Shared | **复用同一套**（链接/复制引用） |
| AI | 本地 llama.cpp（`ILlmService`） | DeepSeek 在线 API + **Harness 编排** |

> 目标：在不废弃既有业务逻辑的前提下，把"单机桌面工具"升级为"企业级 Web 化系统"，并借 DeepSeek 实现更强的 AI 诊疗编排。

---

## 2. 技术选型

### 2.1 后端（Web API）

| 项 | 选型 | 说明 |
|----|------|------|
| 框架 | ASP.NET Core Web API（.NET 9/10） | 与现有内核 `net9.0` 对齐 |
| 架构 | Clean Architecture 复用现有 Application/Domain | 几乎零重写业务逻辑 |
| ORM / DB | **EF Core + PostgreSQL**（主选，多端并发） | 见 §5 数据策略 |
| 认证 | JWT（Bearer）+ 复用现有 PBKDF2 密码哈希 | `AuthService`/`PermissionChecker` 复用 |
| 校验 | FluentValidation（现有 validators 原样复用） | |
| 文档 | Swagger / OpenAPI | 联调与接口契约 |
| 审计 | 复用 `AuditService`（SHA-256 哈希链） | 安全基线不降级 |
| 加密 | 复用 `EncryptionService`（AES-GCM，密钥外置） | 密钥存 `web/backend/secrets/`，gitignored |

### 2.2 前端

| 项 | 选型 | 说明 |
|----|------|------|
| 框架 | **React + TypeScript + Vite** | 已确认 |
| UI 库 | **Ant Design** | 表单一族开箱即用 |
| 图表 | ECharts | 销量 Top、经营报表图表化 |
| 状态 | **Zustand / Redux Toolkit** | 登录态、会话、权限 |
| 路由 | React Router | 与 `Alt+D1~7` 七大模块对应 |
| HTTP | Axios（拦截器承载 JWT 与统一错误处理） | |

### 2.3 AI（DeepSeek Harness）

详见 §6。后端新增 `Clinic.AiHarness` 服务，通过正式 DeepSeek API 完成"疗程化、可编排、可回退"的 AI 组合能力，替代/增强现有 llama.cpp 的预审 7 项规则与病历生成。

---

## 3. 目录结构（web/）

```
web/
├── README.md                     # Web 版说明 + 与存量关系
├── backend/
│   ├── Clinic.sln               # 独立解决方案
│   ├── src/
│   │   ├── Clinic.Api/          # ASP.NET Core 宿主：Controller/Filter/Middleware/DI
│   │   ├── Clinic.Api.Core/     # 契约少量扩展（DTO、服务注册）【新增】
│   │   ├── Clinic.Application/  # ← 链接复用 WPF 版源码
│   │   ├── Clinic.Domain/       # ← 链接复用 WPF 版源码
│   │   ├── Clinic.Shared/       # ← 链接复用 WPF 版源码
│   │   ├── Clinic.Infrastructure.Web/  # 复制改造（去 WPF 依赖，保留 EF/加密/PDF/备份/审计）
│   │   └── Clinic.AiHarness/    # DeepSeek 编排层【新增】
│   ├── tests/
│   │   ├── Clinic.Web.UnitTests/
│   │   └── Clinic.Web.IntegrationTests/
│   └── secrets/                 # gitignored，密钥/Pepper
└── frontend/
    ├── package.json
    ├── vite.config.ts
    ├── src/
    │   ├── api/                 # Axios 封装 + 各模块接口
    │   ├── router/              # 7 大模块路由
    │   ├── stores/              # Pinia（auth/permission/session）
    │   ├── views/               # 患者 / 处方 / 库存 / 收费 / 报表 / AI / 系统
    │   ├── components/          # 通用组件（患者联想、体征校验、金额小计…）
    │   └── utils/
    └── public/
```

### 复用策略要点

- **链接复用（推荐）**：`Clinic.Domain`、`Clinic.Application`、`Clinic.Shared` 三个项目在 Web 解决方案中通过 **ProjectReference + `Compile Include` 链接公共源文件** 直接引用现有 `src/` 文件，不复制（避免双份演进漂移）。
- **复制改造**：`Clinic.Infrastructure` 因强依赖 WPF/llama.cpp 进程管理，复制到 `Clinic.Infrastructure.Web` 后：
  - 移除 WPF/`Microsoft.Extensions.Hosting` 宿主耦合；
  - `QuestPdfService`（A5 处方 PDF）、`EncryptionService`、`PasswordHasher`、仓储、备份 原样保留；
  - LLM 从"本地进程管理"切换为"DeepSeek HTTP 客户端"。
- **完全废弃**：`Clinic.Presentation`（整层 WPF UI）与 `Clinic.AiScribe`（本地进程封装）不再纳入 Web。

> 复用边界通过 `Directory.Build.props` 的 `DefineConstants` 控制，若个别类依赖 WPF API，用条件编译隔离。

---

## 4. 演进路线（阶段划分）

> 每个阶段都可独立交付、独立上线，先跑通核心闭环再扩展。

### Phase 0 — 契约对齐（1~2 天）
- 建 `web/` 骨架，链接复用三个内核项目；
- 用 `dotnet build` 验证内核可在 Web 宿主下编译（无 WPF 依赖残留）；
- 校准 `global.json`（沿用 9.0.308 免得冲突）。

### Phase 1 — 认证 + 核心 CRUD（3~5 天）
- JWT 登录（复用 `AuthService`、PBKDF2、角色/权限）；
- 患者管理、处方 CRUD（含金额按整盒重算、过敏告警、≤5 品、时限规则）；
- 前端：登录页 + 患者 + 处方两大页面闭环。

### Phase 2 — 库存·收费·报表（3~5 天）
- 库存（批次入库、FIFO 扣减、`InventoryLock` 互斥、事务 Serializable）；
- 收费（现金/POS、冲正 `IsReversal`、日结）；
- 经营报表 + 销量 Top（ECharts 前端图表化）。

### Phase 3 — 医生个性化 + 双屏诉求（Web 天然满足）（2~3 天）
- 快捷词库、常用药品套餐、处方模板（随账号云端存储）；
- Web 多标签/多窗口天然支持"双屏"（药品面板可拖到第二块屏幕的浏览器窗口）。

### Phase 4 — DeepSeek AI Harness（4~7 天）✅ 已实现（2026-09）
- 接入 DeepSeek 正式 API + 编排层（详见 §6）；
- 预审 7 项规则、AI 生成病历、问诊助手在线化；
- **实际落地**：`web/backend/src/Clinic.Api/Ai/`（`IModelGateway`/`DeepSeekGateway`/`MockGateway`/`AiHarness`/`IPolicyGate`/`IReplayStore`）+ `AiController`；前端 `web/frontend/src/views/AiPage.tsx`（路由 `/ai`）。API Key 经 `secrets/deepseek.key` 注入，未配置时自动降级 Mock；调用留痕写入 `ai_replay` 表。

### Phase 5 — 部署上线
- 内网服务器 or 云主机 or Docker Compose（推荐）；
- 数据库迁移工具、备份/恢复落地、HTTPS、TLS。

---

## 5. 数据策略

| 场景 | 策略 |
|------|------|
| 主库 | **PostgreSQL**（多端并发、行级锁），由 Docker Compose 编排，数据卷持久化 |
| 存量 SQLite 迁移 | 提供一次性迁移脚本：读 WPF 版 `clinic.db` → 写入 PostgreSQL。加密字段（AES-GCM）与哈希链**必须使用同一密钥与 Pepper**，否则不可解密 |
| 密钥 | 从 WPF `secrets/` 导出 `encryption.key`/`pepper.key` 到 `web/backend/secrets/`（gitignored），保证历史数据可读 |
| 审计链 | 复用 `AuditService`；新旧审计链在迁移后由 `PrevHash` 衔接，保持防篡改连续性 |

---

## 6. DeepSeek AI Harness 架构

> 目标：把 LLM 从"单点工具调用"升级为"可编排、可回退、可观测的多步骤诊疗流程"。对外统一通过**正式 DeepSeek API（HTTP）**，不再依赖本地进程。

### 6.1 抽象层

```
IModelGateway            # 统一的模型调用端口（DeepSeek / 未来可换其他）
 ├─ ChatCompletion(req: ChatRequest) -> ChatResponse
 └─ StructuredGenerate<T>(system, tools, jsonSchema) -> T   # 强制 JSON 结构化输出

IReplayStore             # 对话/病历/处方生成的持久化（审计留痕）
IPolicyGate              # 内容合规 + 剂量安全护栏（与既有过敏/禁忌规则结合）
```

### 6.2 编排（Harness：Tool-Calling + 步骤化）

| 步骤 | 能力 | 输出 |
|------|------|------|
| 1. 会话信息抽取 | 从主诉/体征/历史抽取结构化问诊要素 | 结构化对象 |
| 2. 用药预审 | 调用高危规则引擎（7 项规则 + 模型交叉复核） | 预审报告（通过/风险召回） |
| 3. 病历生成 | 依据问诊要素生成结构化门诊病历草稿 | 病历文本（医生可改） |
| 4. 处方建议 | 结合库存/过敏/禁忌给出候选用药与剂量 | 候选处方（供医生确认） |
| 5. 医患答疑 | RAG 回退客户端知识库后的问答 | 结论 + 引证 |

- **编排器**：按流程编排步骤，任一环节模型返回畸形 JSON，自动走 `StructuredGenerate` 重解析或重试（指数退避），超限降级为"跳过 AI，仅人工"。
- **确定性护栏**：AI 只产出**建议**，最终处方/扣库存/收费一律由业务 Server 校验，AI 永不触碰写库——安全边界不因 AI 而放松。

### 6.3 与现有 `ILlmService` 的关系

- WPF 版 `ILlmService`/`LlamaCppLlmService` 保留在 WPF 分支不变（离线能力）。
- Web 版新增 `IModelGateway` + `AiHarness`，DeepSeek 在线为主；底层网关可与 `ILlmService` 抽象对齐，便于"在线/离线"切换。
- API Key 存 `secrets/`（gitignored），经配置注入，绝不硬编码。

---

## 7. 与存量系统的并行治理

1. **仓库分支**：`main` 继续承载 WPF 存量；`web/v2` 分支承载 Web 变形体开发。
2. **Tag 命名**：存量 `v1.3.0`；Web 发版用 `web-v2.0.0` 等，互不混淆。
3. **CI**：新增 Web 的独立 workflow（`ci-web.yml`），不干扰存量构建。
4. **回归保障**：Domain/Application 内核单元测试在 **两个解决方案中都跑**，确保复用层不被 Web 改造破坏。
5. **不落代码到存量目录**：本改造只写 `web/` 与 `docs/web-rewrite-plan.md`，存量 `src/Clinic.*` 保持原样。

---

## 8. 关键决策（已确认）

| # | 决策 | 结论 |
|---|------|------|
| 1 | 前端框架 | React + TypeScript（Vite + Ant Design + Zustand + ECharts） |
| 2 | 数据库 | PostgreSQL（Docker 编排，数据卷持久化） |
| 3 | 部署形态 | 内网服务器 + Docker Compose（HTTPS/TLS） |
| 4 | 存量数据 | 一次性迁移（复用 encryption.key / pepper.key） |
| 5 | DeepSeek 使用范围 | 完整 Harness（抽取 + 预审 + 病历 + 处方建议 + 答疑） |

### 首期落地顺序（建议）

1. **Phase 0**：搭建 `web/` 骨架，链接复用 Domain/Application/Shared，验证在无 WPF 依赖下编译通过；
2. **Phase 1**：JWT 认证 + 患者/处方核心闭环（含金额重算、过敏告警、处方规则）；
3. **Phase 4**：DeepSeek Harness 编排层（可与 Phase 1 并行设计契约）；
4. **Phase 2/3**：库存/收费/报表 → 个性化；
5. **Phase 5**：Docker 部署 + 存量迁移脚本。