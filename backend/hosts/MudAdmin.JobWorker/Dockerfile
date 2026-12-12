# syntax=docker/dockerfile:1
# MudAdmin.JobWorker 运行镜像（Quartz 执行端，无 HTTP 端口）
#
# 构建上下文必须是 backend/：
#   docker build -f backend/hosts/MudAdmin.JobWorker/Dockerfile -t mudadmin-jobworker backend

# ---------- 构建阶段 ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

WORKDIR /src
COPY . .

RUN dotnet publish hosts/MudAdmin.JobWorker/MudAdmin.JobWorker.csproj \
        -c Release \
        -f net10.0 \
        -p:TargetFrameworks=net10.0 \
        -p:UseAppHost=false \
        --nologo \
        -o /out

# ---------- 运行阶段 ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

# 与 Api 同源的系统依赖：SkiaSharp 需要 fontconfig/freetype；
# libgomp1 兜底 OpenMP 系原生依赖（OCR/版面为纯 C# 内核，ONNX Runtime 已移除）。
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        libfontconfig1 \
        libfreetype6 \
        libgomp1 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /out .

RUN mkdir -p /app/logs \
    && chown -R $APP_UID:$APP_UID /app

USER $APP_UID

ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    TZ=Asia/Shanghai

ENTRYPOINT ["dotnet", "MudAdmin.JobWorker.dll"]
