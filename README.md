# saas-documents

Microservicio **Documents** de **Vital** para carga, consulta controlada, descarga binaria y trazabilidad de estudios clínicos en **PDF** (`CU-04`, `CU-10`, `CU-16` `DOCUMENT_CONSUMPTION` en `GMT-6`), construido con **.NET 10**, **Arquitectura Hexagonal (Ports & Adapters)**, **PostgreSQL 17** con aislamiento físico por clínica (**ADR-0002 Alternativa B**) y validación **JWT RS256** solo por clave pública (**IDENTITY-SEC-01**).

## Arquitectura Hexagonal

```text
src/
  Saas.Documents.Domain/          # Entidades (ClinicalStudyDocument, DocumentAccessAuditEvent), DocumentPolicy (%PDF-, <=10MB, CU-04), reloj GMT-6, Result<T>
  Saas.Documents.Application/     # Puertos (IDocumentRepository, IDocumentBinaryStoragePort, IDocumentAccessControlPort, ITenantAccessStatePort) y Casos de Uso
  Saas.Documents.Infrastructure/  # EF Core 10 + Npgsql multitenant (esquema `documents`, `document_blobs`), resolver CNPG, JwtPublicKeyMaterial RS256 y adaptadores locales
  Saas.Documents.Api/             # Minimal APIs REST v1 (multipart upload, binary PDF streaming, KPI global), OpenAPI (`/openapi/v1.json`), Scalar (`/scalar/v1`) y probes K8s
tests/
  Saas.Documents.UnitTests/       # Pruebas unitarias xUnit de dominio, políticas CU-04/CU-10, resolución CNPG y RS256
  Saas.Documents.IntegrationTests/# Pruebas multi-PostgreSQL 17 con Testcontainers / BDs reales y contrato IDENTITY-SEC-01
  postman/                        # Colección Postman/Newman + PDF de muestra + mint-rs256-tokens.mjs
```

## Aislamiento por clínica (ADR-0002 Alternativa B) y RS256 (`IDENTITY-SEC-01`)

- **Base privada por clínica:** cada clínica posee su propia instancia PostgreSQL 17 (`vital_documents_<clinic>`, esquema `documents`) almacenando metadatos, bitácora y binarios PDF (`document_blobs`) sin mezclar archivos ni filas entre tenants.
- **Resolución CNPG:** `TenantConnectionResolver` soporta secretos montados en `TenantDatabases:SecretsDirectory` (`<tenantId>/uri`, `<tenantId>/{host,port,dbname,username,password,sslmode}` o `<tenantId>.connection`) o `TenantDatabases:Connections`.
- **Solo clave pública RSA:** `saas-documents` acepta únicamente `Jwt:PublicKeyPem` o `Jwt:PublicKeyPemPath` (`>= 2048` bits, `RS256`) y falla cerrado al arrancar si detecta `Jwt:SigningKey` o claves privadas.

## Arranque rápido con Docker Compose

```powershell
cd saas-documents
Copy-Item .env.example .env
# Configura contraseñas locales y JWT_PUBLIC_KEY_PEM (clave publica RSA de saas-identity) en .env
docker compose up -d --build
```

Servicios locales expuestos únicamente en loopback (`127.0.0.1`):
- **API Documents (`vital-documents-api`):** `http://127.0.0.1:8085` (puerto interno `8080`, usuario no root `1654`)
- **PostgreSQL Norte (`vital-documents-norte-db`):** `127.0.0.1:5445` (`vital_documents_norte`)
- **PostgreSQL Valle (`vital-documents-valle-db`):** `127.0.0.1:5446` (`vital_documents_valle`)
- **PostgreSQL Aurora (`vital-documents-aurora-db`):** `127.0.0.1:5447` (`vital_documents_aurora`)
- **OpenAPI v1:** `http://127.0.0.1:8085/openapi/v1.json`
- **Scalar UI:** `http://127.0.0.1:8085/scalar/v1`

## Endpoints principales (`CU-04`, `CU-16`)

- `GET /health`, `GET /health/live`, `GET /health/ready`
- `GET /v1/documents` (filtros: `recordId`, `patientId`, `encounterId`; `ESPECIALISTA` ve estudios de pacientes en vínculo vigente; `AUXILIAR` puede consultar metadatos de los estudios de pacientes vinculados; `ADMIN_CLINICA`/`SUPER_ADMIN` bloqueados `403`)
- `GET /v1/documents/{documentId}` (metadatos + `auditLog`)
- `POST /v1/documents` (`multipart/form-data`: `patientId`, `recordId?`, `encounterId?`, `title`, `previewNote?`, `file`; valida `.pdf`, MIME, magic bytes `%PDF-` y `<= 10 MB`)
- `GET /v1/documents/{documentId}/content` (`application/pdf`, `X-Content-Type-Options: nosniff`, `Cache-Control: private, no-store`; disponible para especialistas y auxiliares con vínculo vigente)
- `GET /v1/metrics/platform/consumption` (KPI global `DOCUMENT_CONSUMPTION` en `GMT-6` exclusivo de `SUPER_ADMIN` sin PII)

## Pruebas locales y CI

```powershell
docker build --target test -t vital-documents-test .
dotnet test tests/Saas.Documents.IntegrationTests/Saas.Documents.IntegrationTests.csproj -c Release
```
