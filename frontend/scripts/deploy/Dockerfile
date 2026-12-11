# ==============================
# Stage 1: 构建阶段
# ==============================
# 与 frontend/package.json 的 engines（^22.18 || ^24）对齐，取 24 作为构建基线
FROM node:24-slim AS builder

# 设置环境变量
ENV PNPM_HOME="/pnpm"
ENV PATH="$PNPM_HOME:$PATH"
# 增加内存限制以防止构建大型项目时 OOM
ENV NODE_OPTIONS=--max-old-space-size=8192
ENV TZ=Asia/Shanghai

# Node 自带 corepack；pnpm 版本由 package.json 的 packageManager（12.21.0）决定，
# 不在 Dockerfile 里硬编码，避免两处版本漂移。必须 enable 才会生成 pnpm 命令。
RUN corepack enable

WORKDIR /app

# 复制项目文件
COPY . .

# 安装依赖；pnpm-lock.yaml 已入库，镜像与 CI 必须 frozen 安装以保证可复现
RUN --mount=type=cache,id=pnpm,target=/pnpm/store pnpm install --frozen-lockfile

# 构建管理端、业务端与移动 H5；原生包由发布流水线注入 HTTPS 地址后构建
RUN pnpm build:admin && pnpm build:biz && pnpm build:app:h5

# ==============================
# Stage 2: 生产环境运行阶段
# ==============================
FROM nginx:stable-alpine AS production

# 清理默认配置并复制自定义 Nginx 配置
# 这里复用了 scripts/deploy/nginx.conf，它监听 80 端口
RUN rm -rf /etc/nginx/conf.d/default.conf
COPY --from=builder /app/scripts/deploy/nginx.conf /etc/nginx/nginx.conf

# 按部署基址复制三端产物，根路径继续提供管理端入口
COPY --from=builder /app/admin/dist /usr/share/nginx/html/admin
COPY --from=builder /app/home/dist /usr/share/nginx/html/biz
COPY --from=builder /app/app/dist /usr/share/nginx/html/m
COPY --from=builder /app/admin/dist/index.html /usr/share/nginx/html/index.html

# 暴露端口 (与 nginx.conf 保持一致)
EXPOSE 80

# 启动 Nginx
CMD ["nginx", "-g", "daemon off;"]
