# ── 构建阶段 ──
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# 复制内核三层 + 共享宿主配置（链接复用，需与 csproj 相对路径对应）
COPY Directory.Build.props .
COPY global.json .
COPY src/Clinic.Domain/ src/Clinic.Domain/
COPY src/Clinic.Application/ src/Clinic.Application/
COPY src/Clinic.Shared/ src/Clinic.Shared/
COPY web/backend/ backend/

WORKDIR /src/backend
RUN dotnet restore Clinic.Web.sln
RUN dotnet publish src/Clinic.Api/Clinic.Api.csproj -c Release -o /app --no-restore

# ── 运行阶段 ──
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
# curl 供 compose 健康检查探针使用（运行镜像默认不含）
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Clinic.Api.dll"]
