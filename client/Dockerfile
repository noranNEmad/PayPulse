# ==============================================================================
# PayPulse React 18 + Vite Frontend — Production Multi-Stage Dockerfile
# Best practices applied:
#   1. Layer caching: COPY package*.json + npm ci BEFORE COPY . .
#   2. Minimal footprint: node:20-alpine -> nginxinc/nginx-unprivileged:1.27-alpine
#   3. Security: runs strictly as non-root user (UID 101 / nginx) on port 8080
# ==============================================================================

# ---------- Stage 1: Build with Node 20 Alpine ----------
FROM node:20-alpine AS build
WORKDIR /app

# 1) Copy dependency manifests ONLY first so npm ci layer is cached across code edits
COPY package.json package-lock.json ./
RUN npm ci

# 2) Copy application source and compile TypeScript + Vite production bundle
COPY . .
RUN npm run build

# ---------- Stage 2: Minimal Non-Root Nginx Alpine Runtime ----------
FROM nginxinc/nginx-unprivileged:1.27-alpine AS final

# Remove default site config and copy our SPA + /api proxy config (port 8080)
COPY --chown=101:101 nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build --chown=101:101 /app/dist /usr/share/nginx/html

# 3) Explicitly enforce non-root user (nginx = UID 101)
USER 101

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD wget --no-verbose --tries=1 --spider http://localhost:8080/ || exit 1

CMD ["nginx", "-g", "daemon off;"]
