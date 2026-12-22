# syntax=docker/dockerfile:1.7
# BP Bastion web: static SPA behind nginx (unprivileged), which also reverse-proxies /api to the Api.
# Build context: web/.   docker build -t bpbastion/web:local web

FROM node:26.15.1-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts
COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.31.7-alpine AS runtime
COPY nginx/default.conf nginx/security-headers.inc /etc/nginx/conf.d/
COPY --chmod=755 nginx/40-bp-proxy.sh /docker-entrypoint.d/
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=5 \
    CMD ["wget", "-q", "-O", "/dev/null", "http://127.0.0.1:8080/healthz"]
