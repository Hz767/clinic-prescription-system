# 陈医生诊所处方系统 · Web 版

> 版本基线：`web-v2.0.0`（开发中）| 状态：**Phase 0 骨架**

Web 版是现有 WPF 桌面系统（`v1.3.0` 已归档）的**独立变形体**。它复用同一套业务内核（`src/Clinic.Domain`、`src/Clinic.Application`、`src/Clinic.Shared`），通过浏览器访问，独立演进、独立部署，**绝不改动存量 WPF 代码**。

## 已确认技术选型

| 层 | 选型 |
|----|------|
| 后端 | ASP.NET Core Web API（.NET 9）+ JWT 认证 |
| 数据库 | PostgreSQL（Docker 数据卷持久化） |
| 前端 | React + TypeScript + Vite + Ant Design + Zustand + ECharts |
| 部署 | 内网服务器 + Docker Compose |
| AI | 完整 DeepSeek Harness（编写中） |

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

```bash
dotnet run --project web/backend/src/Clinic.Api/Clinic.Api.csproj --urls "http://localhost:5088"
```

### 2. 启动前端

```bash
cd web/frontend
npm install
npm run dev    # http://localhost:5173（/api 自动代理到 5088）
```

### 3. 登录（Phase 0 占位）

打开 <http://localhost:5173>，使用开发占位账号登录（仅开发环境生效，Phase 1 替换为真实 `AuthService`）：

- 账号：`admin` / 密码 `admin123`

### 接口自测

| 端点 | 说明 |
|------|------|
| `GET /api/health` | 匿名健康检查 |
| `POST /api/auth/token` | 开发占位登录，返回 JWT |
| `GET /api/health/ping` | 受保护示例，需 `Authorization: Bearer <token>` |

## Docker 部署

```bash
cd web
docker compose up -d --build
# 前端  http://localhost:8080
# 后端  http://localhost:5088
# 数据库 localhost:5432 (clinic/clinic_dev_pw)
```

> `docker-compose.yml` 中的密码 / JWT 密钥为**开发占位**，生产前必须用环境变量或 secret 覆盖，详见改造方案 §5。

## 演进状态

- [x] Phase 0 — 骨架：内核链接复用、JWT 管道、React 脚手架、Docker 编排
- [ ] Phase 1 — 真实认证（AuthService） + 患者/处方核心闭环
- [ ] Phase 2 — 库存/收费/报表
- [ ] Phase 3 — 医生个性化
- [ ] Phase 4 — DeepSeek Harness
- [ ] Phase 5 — 部署 + 存量数据迁移