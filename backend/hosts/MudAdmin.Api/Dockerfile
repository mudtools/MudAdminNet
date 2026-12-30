# syntax=docker/dockerfile:1
# MudAdmin.Api 运行镜像（框架依赖，运行于 aspnet:10.0）
#
# 构建上下文必须是 backend/（Directory.Build.props、Directory.Packages.props 在根上）：
#   docker build -f backend/hosts/MudAdmin.Api/Dockerfile -t mudadmin-api backend
#
# 工程是 net10.0;net11.0 双目标，发布必须把整条工程图钉到单一 TFM
# （与 scripts/backend-publish.bat 的 -f + -p:TargetFrameworks 做法一致）。
# 需要 net11 镜像时，把 SDK/运行时 tag 一起改成 11.0 并同步 -f。

# ---------- 构建阶段 ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

WORKDIR /src
COPY . .

RUN dotnet publish hosts/MudAdmin.Api/MudAdmin.Api.csproj \
        -c Release \
        -f net10.0 \
        -p:TargetFrameworks=net10.0 \
        -p:UseAppHost=false \
        --nologo \
        -o /out

# ---------- 运行阶段 ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

# SkiaSharp（验证码、文档 OCR 渲染）走系统 fontconfig/freetype；
# libgomp1 兜底 OpenMP 系原生依赖（OCR/版面为 SimdPaddleOCR 纯 C# 内核，ONNX Runtime 已移除）；curl 供 HEALTHCHECK 与探针使用。
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        libfontconfig1 \
        libfreetype6 \
        libgomp1 \
        curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /out .

# 安装向导写 appsettings.Install.json、Serilog 写 logs/、上传落 upload/，
# 都必须对非 root 运行用户可写。
RUN mkdir -p /app/logs /app/upload \
    && chown -R $APP_UID:$APP_UID /app

USER $APP_UID

# appsettings.json 默认 "Urls": "http://localhost:5000"，容器内必须监听所有网卡；
# 环境变量优先级高于 appsettings，因此这里可直接覆盖。
ENV ASPNETCORE_URLS=http://+:5000 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    TZ=Asia/Shanghai

EXPOSE 5000

# /health 是静态 liveness（不触达 DB/Redis）；/health/ready 才是依赖就绪探针
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
    CMD curl -fsS http://127.0.0.1:5000/health || exit 1

ENTRYPOINT ["dotnet", "MudAdmin.Api.dll"]
