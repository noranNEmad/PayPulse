# ==============================================================================
# PayPulse .NET 10 Backend — Production Multi-Stage Dockerfile
# Best practices applied:
#   1. Layer caching: copy *.csproj & restore BEFORE copying source code
#   2. Minimal footprint: Alpine base images (sdk:10.0-alpine -> aspnet:10.0-alpine)
#   3. Security: runs strictly as non-root built-in user ($APP_UID) on port 8080
# ==============================================================================

# ---------- Stage 1: Restore & Build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

# 1) Copy project files ONLY first so NuGet restore layer stays cached
COPY PayPulse.slnx ./
COPY src/PayPulse.Domain/PayPulse.Domain.csproj src/PayPulse.Domain/
COPY src/PayPulse.Application/PayPulse.Application.csproj src/PayPulse.Application/
COPY src/PayPulse.Infrastructure/PayPulse.Infrastructure.csproj src/PayPulse.Infrastructure/
COPY src/PayPulse.API/PayPulse.API.csproj src/PayPulse.API/

RUN dotnet restore src/PayPulse.API/PayPulse.API.csproj

# 2) Now copy source code and publish
COPY src/ src/

RUN dotnet publish src/PayPulse.API/PayPulse.API.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# ---------- Stage 2: Minimal Non-Root Alpine Runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS final

# Required for globalization/currency formatting (USD, EGP, SAR, AED) on Alpine
RUN apk add --no-cache icu-libs wget

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production

WORKDIR /app
COPY --from=build --chown=$APP_UID:$APP_UID /app/publish .

# 3) Never run as root — switch to official non-root ASP.NET user
USER $APP_UID

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD wget --no-verbose --tries=1 --spider http://localhost:8080/api/health || exit 1

ENTRYPOINT ["dotnet", "PayPulse.API.dll"]
