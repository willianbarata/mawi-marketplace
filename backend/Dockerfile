# Imagem da API do MAWI Marketplace (.NET 9). Contexto de build: a raiz do repositório.
#   docker build -f backend/Dockerfile .
# Variáveis de ambiente e passo a passo no EasyPanel: docs/deploy/easypanel.md
ARG HOST_PROJECT=Mawi.Market.Api

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG HOST_PROJECT
# Preenchido pelo Docker (amd64 ou arm64): publica só as bibliotecas nativas do Linux da máquina de destino.
ARG TARGETARCH
WORKDIR /src
COPY backend/ .
RUN case "$TARGETARCH" in arm64) RID=linux-arm64 ;; *) RID=linux-x64 ;; esac && \
    dotnet publish "src/Host/${HOST_PROJECT}/${HOST_PROJECT}.csproj" -c Release -o /app \
      -r "$RID" --self-contained false /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
ARG HOST_PROJECT
ENV HOST_DLL=${HOST_PROJECT}.dll \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
WORKDIR /app
COPY --from=build /app .
COPY backend/docker-entrypoint.sh /usr/local/bin/docker-entrypoint.sh
RUN chmod +x /usr/local/bin/docker-entrypoint.sh
USER app
EXPOSE 8080
ENTRYPOINT ["/usr/local/bin/docker-entrypoint.sh"]
