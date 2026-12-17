# Storage compatível com S3 (SeaweedFS) com credenciais por variável. Contexto de build: a raiz do repositório.
# Variáveis: S3_ACCESS_KEY, S3_SECRET_KEY. Porta S3: 9000. Dados em /data (use um volume).
FROM chrislusf/seaweedfs:latest
COPY infra/storage/docker-entrypoint.sh /usr/local/bin/storage-entrypoint.sh
RUN chmod +x /usr/local/bin/storage-entrypoint.sh
EXPOSE 9000
ENTRYPOINT ["/usr/local/bin/storage-entrypoint.sh"]
