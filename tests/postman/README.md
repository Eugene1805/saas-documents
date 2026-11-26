# Pruebas Postman / Newman para `saas-documents`

1. Levantar `saas-documents` (configurando `JWT_PUBLIC_KEY_PEM` en `.env` con la clave pública RSA exportada de `saas-identity`):

```powershell
cd saas-documents
docker compose up -d --build
```

2. Generar entorno temporal con tokens RS256 firmados por la clave privada de prueba local:

```powershell
node tests/postman/mint-rs256-tokens.mjs `
  --private-key ..\jwt-private.pem `
  --base-url http://documents-api:8080 `
  --out tests/postman/.tmp-documents-env.json
```

3. Ejecutar la colección automatizada contra el stack Docker vivo:

```powershell
docker run --rm --network saas-documents_default `
  -v "${PWD}/tests/postman:/etc/newman:ro" `
  postman/newman:alpine run /etc/newman/Vital.Documents.postman_collection.json `
  --working-dir /etc/newman `
  -e /etc/newman/.tmp-documents-env.json
```
