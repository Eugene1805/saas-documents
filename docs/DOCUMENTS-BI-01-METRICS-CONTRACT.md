# DOCUMENTS-BI-01 — Contrato de Métricas de Consumo Documental (BI-D03)

## Operación

- **Ruta HTTP:** `GET /v1/metrics/platform/consumption`
- **Rol permitido:** `SUPER_ADMIN` global (sin claim `tenant_id` en el JWT).
- **Contexto de tenant:** Global. Tokens `SUPER_ADMIN` con `tenant_id` son rechazados con `401`. Roles clínicos son rechazados con `403 FORBIDDEN_METRICS_ROLE`.
- **Parámetros opcionales:** `fromDateGmt6` y `toDateGmt6` (`yyyy-MM-dd`, `fromDateGmt6 <= toDateGmt6`).
- **Identificador de KPI (`kpiKey`):** `DOCUMENT_CONSUMPTION`.

## Unidad de Medida (`FileSizeKb` / `totalSizeKb`)

- Verificado en `DocumentPolicy` (`Math.Max(1, (int)Math.Ceiling(pdfBytes.Length / 1024d))`):
  - `FileSizeKb` representa **KiB binarios** (división por `1024.0` bytes, no kilobytes decimales de `1000`), redondeado hacia arriba (`Math.Ceiling`) y acotado a un mínimo de `1` KiB por documento.
  - `totalSizeKb` es la suma (`long`, `int64`) de `FileSizeKb` por documento en persistencia, sin descargar ni leer contenido binario.
  - Representa el volumen registrado de metadatos documentales en `documents.clinical_study_documents`, **no** el espacio físico exacto en disco ocupado por volúmenes de Kubernetes/PostgreSQL.
- `totalDocuments` usa `long` (`int64`) para evitar desbordamientos ante volúmenes grandes.
- Se conservan los nombres `totalDocuments` y `totalSizeKb` para preservar compatibilidad con consumidores existentes.

## Semántica Temporal

- Las fechas `fromDateGmt6` y `toDateGmt6` se convierten a límites UTC semiabiertos `[StartUtc, EndExclusiveUtc)` en offset fijo GMT-6 (`06:00:00Z` a `06:00:00Z` del día siguiente).
- El filtro se aplica sobre `ClinicalStudyDocument.UploadedAtUtc`.
- `evaluatedAtGmt6`: instante de evaluación en formato `yyyy-MM-ddTHH:mm:ss-06:00`.

## Cobertura Explícita (`coverage`)

- **Universo descubrible:** `ITenantConnectionResolver.ListConfiguredTenantIds()`.
- **`coverage.source`:** `CONFIGURED_TENANT_DATABASES`.
- **`coverage.isAuthoritativeGlobal`:** `false`.
- **`coverage.coveredTenantIds`:** UUIDs consultados correctamente (en orden ascendente), incluidos en `data.byTenant` incluso cuando su conteo sea `0`.
- **`coverage.unavailableTenantIds`:** UUIDs cuya base falló `VerifyBoundTenantAsync` (solo lectura sin migraciones) o conectividad.
- Si `configuredTenantCount == 0` o `unavailableTenantIds.Count > 0`, responde `200 OK` con `status = "UNAVAILABLE"` y `data = null`.

## Compatibilidad Real y Cambios de Comportamiento (vs. `4d0adb59`)

Este cambio **no es exclusivamente aditivo** en el comportamiento ante errores de plataforma ni en el formato OpenAPI de `totalDocuments`:

1. **Indisponibilidad de base configurada (`HTTP 503` -> `HTTP 200` `UNAVAILABLE`):**
   - **Antes (`4d0adb59`):** `EfDocumentRepository.GetPlatformConsumptionAsync` propagaba `TenantDatabaseUnavailableException` hacia `TenantDatabaseExceptionHandler`, devolviendo `HTTP 503` `ProblemDetails`.
   - **Ahora:** `GetPlatformConsumptionByTenantAsync` captura `TenantDatabaseUnavailableException` por clínica, registra warning estructurado, agrega el UUID a `coverage.unavailableTenantIds`, continúa evaluando las demás bases configuradas y devuelve `HTTP 200` con `status = "UNAVAILABLE"`, `data = null`, `reason = "ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE"` y `coverage` completa.
2. **Cero bases configuradas (`AVAILABLE (0/0)` -> `UNAVAILABLE`):**
   - **Antes (`4d0adb59`):** con 0 bases configuradas devolvía `status = "AVAILABLE"` y `data = { totalDocuments: 0, totalSizeKb: 0 }`.
   - **Ahora:** devuelve `HTTP 200` con `status = "UNAVAILABLE"`, `data = null` y `reason = "NO_CONFIGURED_TENANT_DATABASES"`.
3. **Tipo de `totalDocuments` (`int32` -> `int64`):**
   - `DocumentConsumptionDataDto.TotalDocuments` (y `TenantDocumentConsumptionDto.TotalDocuments`) pasan de `int` (`int32`) a `long` (`int64` en OpenAPI) para evitar desbordamientos en agregaciones globales. En JSON/JavaScript es transparente hasta `2^53 - 1`; clientes C# tipados generados desde OpenAPI deben mapear `totalDocuments` como `long`/`Int64`.
4. **Nulabilidad de `data`:** `PlatformDocumentConsumptionMetricResponse.Data` ya era anulable previamente en `4d0adb59`.
5. **Consumidores locales inspeccionados:**
   - `Vital` (`src/services/documentsClient.ts:65-76, 441-452` y `PlatformBiPage.tsx:79-88`) ya soporta `HTTP 200` `UNAVAILABLE`, `data: null`, `reason` y `number` en `totalDocuments`.
   - `Vital.Documents.postman_collection.json` (ítems 16–18) y `MultiTenantIsolationIntegrationTests.cs:86` pasan sin cambios.
   - `saas-business-intelligence` aún no tiene cliente HTTP para Documents.
6. **Limitación de aprovisionamiento:** `TenantConnectionResolver` y `DocumentsDbInitializer` solo conocen `TenantDatabases:SecretsDirectory` y `TenantDatabases:Connections`. No distinguen una clínica legítimamente excluida de una clínica esperada cuya configuración falte. Por ello `coverage.source = "CONFIGURED_TENANT_DATABASES"` y `coverage.isAuthoritativeGlobal = false`; BI concilia contra `saas-platform`.

## Ejemplos JSON Sintéticos

### 1. `AVAILABLE` con datos

```json
{
  "kpiKey": "DOCUMENT_CONSUMPTION",
  "status": "AVAILABLE",
  "data": {
    "totalDocuments": 3,
    "totalSizeKb": 514,
    "byTenant": [
      {
        "tenantId": "11111111-1111-1111-1111-111111111111",
        "totalDocuments": 2,
        "totalSizeKb": 266
      },
      {
        "tenantId": "22222222-2222-2222-2222-222222222222",
        "totalDocuments": 1,
        "totalSizeKb": 248
      }
    ]
  },
  "coverage": {
    "source": "CONFIGURED_TENANT_DATABASES",
    "isAuthoritativeGlobal": false,
    "configuredTenantCount": 2,
    "coveredTenantCount": 2,
    "coveredTenantIds": [
      "11111111-1111-1111-1111-111111111111",
      "22222222-2222-2222-2222-222222222222"
    ],
    "unavailableTenantIds": []
  },
  "evaluatedAtGmt6": "2026-12-02T20:02:00-06:00",
  "periodStartGmt6": "2026-11-01",
  "periodEndGmt6": "2026-11-30",
  "reason": null
}
```

### 2. `AVAILABLE` con cero real

```json
{
  "kpiKey": "DOCUMENT_CONSUMPTION",
  "status": "AVAILABLE",
  "data": {
    "totalDocuments": 0,
    "totalSizeKb": 0,
    "byTenant": [
      {
        "tenantId": "11111111-1111-1111-1111-111111111111",
        "totalDocuments": 0,
        "totalSizeKb": 0
      }
    ]
  },
  "coverage": {
    "source": "CONFIGURED_TENANT_DATABASES",
    "isAuthoritativeGlobal": false,
    "configuredTenantCount": 1,
    "coveredTenantCount": 1,
    "coveredTenantIds": [
      "11111111-1111-1111-1111-111111111111"
    ],
    "unavailableTenantIds": []
  },
  "evaluatedAtGmt6": "2026-12-02T20:02:00-06:00",
  "periodStartGmt6": "2025-01-01",
  "periodEndGmt6": "2025-01-31",
  "reason": null
}
```

### 3. `UNAVAILABLE` por cobertura incompleta / base indisponible

```json
{
  "kpiKey": "DOCUMENT_CONSUMPTION",
  "status": "UNAVAILABLE",
  "data": null,
  "coverage": {
    "source": "CONFIGURED_TENANT_DATABASES",
    "isAuthoritativeGlobal": false,
    "configuredTenantCount": 2,
    "coveredTenantCount": 1,
    "coveredTenantIds": [
      "11111111-1111-1111-1111-111111111111"
    ],
    "unavailableTenantIds": [
      "33333333-3333-3333-3333-333333333333"
    ]
  },
  "evaluatedAtGmt6": "2026-12-02T20:02:00-06:00",
  "periodStartGmt6": null,
  "periodEndGmt6": null,
  "reason": "ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE"
}
```
