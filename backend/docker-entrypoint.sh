#!/bin/sh
# RUN_MIGRATIONS=true: aplica as migrações (usuário dono dos schemas) antes de subir.
# Ligue na API (o marketplace tem um único processo .NET).
set -e

if [ "$RUN_MIGRATIONS" = "true" ]; then
  echo "Aplicando migrações..."
  dotnet "$HOST_DLL" migrate
fi

exec dotnet "$HOST_DLL" "$@"
