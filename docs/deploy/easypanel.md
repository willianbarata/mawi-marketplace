# Deploy no EasyPanel — MAWI Marketplace

Cada sistema roda em um contêiner próprio. No EasyPanel, cada linha da tabela abaixo é um serviço dentro de um mesmo projeto (sugestão de nome: `market`). Os apps Expo (`mobile`, `partner`, `courier`) vão para as lojas e não têm contêiner.

> Alternativa: um serviço do tipo **Compose** apontando para `infra/docker-compose.prod.yml`. Sobe tudo de uma vez, com as mesmas imagens. Os nomes internos passam a ser os nomes do compose (`postgres`, `api`...), que já estão no arquivo.

## Serviços

**Em todos os serviços que vêm do GitHub:** caminho de build `/` (a raiz) e, no campo do arquivo, o caminho completo do Dockerfile, como na coluna abaixo.

| Serviço | Origem | Arquivo do Dockerfile | Porta | Domínio | Volume |
|---|---|---|---|---|---|
| `postgres` | imagem `postgis/postgis:17-3.5` | — | 5432 | — (interno) | `/var/lib/postgresql/data` |
| `redis` | imagem `redis:7-alpine` (ou serviço Redis do EasyPanel) | — | 6379 | — (interno) | `/data` |
| `typesense` | imagem `typesense/typesense:27.1` | — | 8108 | — (interno) | `/data` |
| `storage` | GitHub | `infra/storage/Dockerfile` | 9000 | opcional (`arquivos.seudominio`) | `/data` |
| `api` | GitHub | `backend/Dockerfile` | 8080 | `api.seudominio` | — |
| `web` | GitHub | `Dockerfile.web` | 3000 | `seudominio` | — |
| `partner-web` | GitHub | `Dockerfile.web` | 3000 | `parceiro.seudominio` | — |
| `backoffice` | GitHub | `Dockerfile.web` | 3000 | `admin.seudominio` | — |

**Nome interno:** no EasyPanel um serviço fala com outro por `<projeto>_<serviço>`. Com o projeto `market`, o banco é `market_postgres`, a API é `market_api` e assim por diante.

**Ordem para subir:** `postgres`, `redis`, `typesense`, `storage` → `api` → apps web.

## Variáveis de ambiente

Gere os segredos com `openssl rand -hex 32`. Use senhas **só com letras e números**. O modelo completo está em `infra/prod.env.example`.

### postgres
```
POSTGRES_USER=mawi_market
POSTGRES_PASSWORD=<senha>
POSTGRES_DB=mawi_market
```

### redis
Comando: `redis-server --requirepass <REDIS_PASSWORD>`

### typesense
Comando: `--data-dir /data --api-key <TYPESENSE_API_KEY>`

### storage
```
S3_ACCESS_KEY=<chave>
S3_SECRET_KEY=<segredo>
```

### api
```
RUN_MIGRATIONS=true
Database__ConnectionString=Host=market_postgres;Port=5432;Database=mawi_market;Username=mawi_market;Password=<POSTGRES_PASSWORD>
Database__MigrationsConnectionString=Host=market_postgres;Port=5432;Database=mawi_market;Username=mawi_market;Password=<POSTGRES_PASSWORD>
Jwt__SigningKey=<segredo>
Realtime__RedisConnectionString=market_redis:6379,password=<REDIS_PASSWORD>
Search__TypesenseUrl=http://market_typesense:8108
Search__TypesenseApiKey=<TYPESENSE_API_KEY>
Storage__Provider=s3
Storage__ServiceUrl=http://market_storage:9000
Storage__Bucket=mawi-market
Storage__AccessKey=<S3_ACCESS_KEY>
Storage__SecretKey=<S3_SECRET_KEY>
Cors__Origins__0=https://seudominio
Cors__Origins__1=https://parceiro.seudominio
Cors__Origins__2=https://admin.seudominio
```
`RUN_MIGRATIONS=true` aplica as migrações a cada deploy, antes de a API subir. O app mobile chama a API direto (sem CORS).

### web, partner-web, backoffice
```
APP=web                       # partner-web | backoffice
NEXT_PUBLIC_MARKET_API_URL=https://api.seudominio
NEXT_PUBLIC_SITE_URL=https://seudominio
MARKET_API_URL=http://market_api:8080
```
Opcionais: `NEXT_PUBLIC_MAP_TILES_URL` e `NEXT_PUBLIC_MAP_ATTRIBUTION` (o padrão é o OpenStreetMap).
`APP` e as `NEXT_PUBLIC_*` são usadas **no build** (o EasyPanel repassa as variáveis do serviço como build args). Mudou alguma delas: faça um novo deploy.

## Cuidados
- **Backup**: ative o backup do volume do `postgres` no EasyPanel ou agende `pg_dump`.
- O `seed-demo` só roda em Development: produção sobe sem dados de demonstração.
- Desenvolvimento local continua em `infra/docker-compose.yml`.

## Testar o compose de produção na máquina
```
cp infra/prod.env.example infra/.env    # preencha
docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d --build
```
