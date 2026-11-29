# 陈医生诊所处方系统 · Web 版

> 版本基线：`web-v2.0.0`（开发中）| 状态：**Phase 2-4 库存 / 收费 / 报表 + DeepSeek AI（联调验证通过）**

Web 版是现有 WPF 桌面系统（`v1.3.0` 已归档）的**独立变形体**。它复用同一套业务内核（`src/Clinic.Domain`、`src/Clinic.Application`、`src/Clinic.Shared`），通过浏览器访问，独立演进、独立部署，**绝不改动存量 WPF 代码**。

## 已确认技术选型

| 层 | 选型 |
|----|------|
| 后端 | ASP.NET Core Web API（.NET 9）+ JWT 认证 |
| 数据库 | PostgreSQL（Docker 数据卷持久化） |
| 前端 | React + TypeScript + Vite + Ant Design + Zustand + ECharts |
| 部署 | 内网服务器 + Docker Compose |
| AI | 完整 DeepSeek Harness（已实现） |

> 完整改造方案见 [docs/web-rewrite-plan.md](../docs/web-rewrite-plan.md)。

## 目录结构

```
web/
├── backend/
│   ├── Clinic.Web.sln          # 独立解决方案
│   └── src/Clinic.Api/         # 宿主：Controllers / Auth / Program
│       ├── Auth/               # JWT 选项与 Token 工厂
│       ├── Controllers/        # Health、Auth（Phase1 接真实认证）
│       └── appsettings.json    # Jwt 配置（生产用环境变量覆盖）
├── frontend/                   # React + TS + Vite 应用
│   ├── src/api/                # Axios 客户端与接口
│   ├── src/layouts/            # 主布局（七大模块侧边栏）
│   ├── src/stores/             # Zustand（登录态）
│   └── src/views/              # 登录页、工作台
├── backend/Dockerfile          # 后端镜像
├── frontend/Dockerfile         # 前端镜像（nginx）
├── docker-compose.yml          # postgres + backend + frontend
└── .gitignore
```

### 内核复用方式

`Clinic.Api.csproj` 通过 **ProjectReference 链接引用仓库根的内核项目**：

```
..\..\..\..\src\Clinic.Domain\Clinic.Domain.csproj
..\..\..\..\src\Clinic.Application\Clinic.Application.csproj
..\..\..\..\src\Clinic.Shared\Clinic.Shared.csproj
```

零复制、零漂移：任何对内核的修改在两个解决方案中同步生效（单元测试也同时跑在内核项目上做回归保障）。

## 本地开发

### 1. 启动后端

> 前提：本地 `PostgreSQL` 已运行在 `localhost:25432`，库名 `clinic`、账号端口为 `25432` 时所映射（Docker 映射见下方）。

```bash
dotnet run --project web/backend/src/Clinic.Api/Clinic.Api.csproj --urls "http://localhost:5269"
```

### 2. 启动前端

```bash
cd web/frontend
npm install
npm run dev    # http://localhost:7200（/api 自动代理到 5269）
```

> 注：本机 `5173` 部分端口处于 Windows 保留/被占区间，Vite 已固定使用 `7200`。

### 3. 登录

打开 <http://localhost:7200>，使用种子账号登录（Phase 1 已接真实 `AuthService` + PBKDF2 鉴权 + JWT）：

- 账号：`admin` / 密码 `admin123`（角色 Dr）

### 接口自测

| 端点 | 说明 |
|------|------|
| `GET /api/health` | 匿名健康检查 |
| `POST /api/auth/login` | 真实登录（PBKDF2），返回 JWT |
| `GET /api/health/ping` | 受保护示例，需 `Authorization: Bearer <token>` |
| `GET/POST /api/patients` | 患者列表 / 建档（联想搜索见 `SearchByName`） |
| `GET /api/drugs` | 药品主档列表 |
| `POST /api/prescriptions` | 创建处方草稿（含诊疗费 `consultationFee` 与本次就诊体征） |
| `POST /api/prescriptions/{id}/items` | 添加药品明细 |
| `GET /api/prescriptions/{id}/blockers` | 阻断项（过敏/交互/库存）检查 |
| `POST /api/prescriptions/{id}/save` | 保存处方（可携带 `overrideReason`） |
| `POST /api/prescriptions/{id}/pdf` | 生成 A5 PDF |
| `GET /api/prescriptions/{id}/pdf/file` | 下载已生成的 PDF（需登录，文件流返回，不做匿名静态暴露） |
| `GET /api/prescriptions/history` | 处方历史查询 |
| `POST /api/prescriptions/{id}/review` | 药师审核（Saved → Reviewed） |
| `POST /api/prescriptions/{id}/dispense` | 发药（Paid → Dispensed，FIFO 扣库存） |
| `POST /api/prescriptions/{id}/void` | 作废处方（回退库存 + 已收费自动冲正，必填原因） |
| `GET/POST /api/inventory/stock` | 库存汇总 / 入库 |
| `POST /api/inventory/stock-out` | 手动出库（报损/调拨） |
| `GET /api/inventory/stock/{drugId}/batches` | 指定药品库存批次明细 |
| `GET /api/inventory/expiry` | 效期预警 |
| `GET /api/inventory/stock-in-history` | 入库流水 |
| `POST /api/billing/prescriptions/{id}/charge` | 收费（仅 Reviewed，金额强一致） |
| `POST /api/billing/prescriptions/{id}/refund` | 退费（仅 Paid，冲正+恢复库存） |
| `GET /api/billing/payments` | 收费流水（含退费冲正记录） |
| `GET /api/billing/reports/daily` | 日结报表（有效收费 = 非冲正 − 冲正） |
| `GET /api/billing/reports/top-drugs` | 药品销量排行 |
| `GET /api/ai/status` | AI 网关状态（在线 DeepSeek / 离线 Mock） |
| `GET /api/ai/{id}/precheck` | 7 项规则预审（纯本地，复用内核） |
| `POST /api/ai/extract` | AI 问诊要素抽取 |
| `POST /api/ai/record` | AI 病历草稿生成 |
| `POST /api/ai/prescription` | AI 处方建议（仅建议，不入库） |
| `POST /api/ai/ask` | AI 医患答疑（结论 + 引证） |

> **AI Key 配置**：将 DeepSeek API Key 写入 `web/backend/src/Clinic.Api/secrets/deepseek.key`（已 gitignore），或设置环境变量 `DeepSeek__ApiKey`。未配置时后端自动降级为离线 Mock，AI 页面示警"离线模拟模式"。所有 AI 调用留痕记录于 `ai_replay` 表。AI 全程只产建议，不触碰任何写库操作。

## Docker 部署

```bash
cd web
docker compose up -d --build
# 前端  http://localhost:8080
# 后端  http://localhost:5269
# 数据库 localhost:25432 (clinic/clinic_dev_pw)
```

> `docker-compose.yml` 中的密码 / JWT 密钥为**开发占位**，生产前必须用环境变量或 secret 覆盖，详见改造方案 §5。

## 演进状态

- [x] Phase 0 — 骨架：内核链接复用、JWT 管道、React 脚手架、Docker 编排
- [x] Phase 1 — 真实认证（AuthService） + 患者/处方核心闭环（联调验证通过）
- [x] Phase 2 — 库存 / 收费 / 报表（联调验证通过）
- [x] Phase 3 — 医生个性化（快捷词库 / 常用套餐 / 处方模板）
- [x] Phase 4 — DeepSeek Harness（在线 API + 离线降级，浏览器端到端验证通过）
- [ ] Phase 5 — 部署 + 存量数据迁移