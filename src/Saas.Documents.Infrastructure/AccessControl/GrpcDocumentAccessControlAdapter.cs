using Grpc.Core;
using Microsoft.Extensions.Logging;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Security;
using Saas.Contracts.ClinicalAccess.V1;

namespace Saas.Documents.Infrastructure.AccessControl;

internal sealed class GrpcDocumentAccessControlAdapter(
    InternalGrpcClient<ClinicalAccessService.ClinicalAccessServiceClient> transport,
    ILogger<GrpcDocumentAccessControlAdapter> logger) : IDocumentAccessControlPort
{
    public async Task<DocumentAccessResult> EvaluateDocumentAccessAsync(
        Guid actorAccountId, Guid tenantId, OrgRole actorRole, Guid patientId,
        Guid? recordId, Guid? encounterId, DocumentAccessOperation operation, CancellationToken cancellationToken = default)
    {
        var capability = operation switch
        {
            DocumentAccessOperation.ReadStudyPdf => ClinicalAccessCapability.DocumentsReadStudy,
            DocumentAccessOperation.UploadStudyPdf => ClinicalAccessCapability.DocumentsUploadStudy,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        var client = new ClinicalAccessService.ClinicalAccessServiceClient(transport.Channel);
        try
        {
            using var call = client.EvaluatePatientAccessAsync(new EvaluatePatientAccessRequest
            {
                TenantId = tenantId.ToString("D"),
                ActorAccountId = actorAccountId.ToString("D"),
                ClaimedRole = actorRole.ToString(),
                PatientId = patientId.ToString("D"),
                RecordId = recordId?.ToString("D") ?? string.Empty,
                EncounterId = encounterId?.ToString("D") ?? string.Empty,
                Capability = capability
            }, transport.Call(cancellationToken));
            var reply = await call.ResponseAsync;
            return reply.Outcome switch
            {
                AccessEvaluationOutcome.Allowed when Guid.TryParseExact(reply.ResolvedRecordId, "D", out var resolved) &&
                    resolved != Guid.Empty && (recordId is null || recordId == resolved) && ValidBasis(actorRole, reply.AccessBasis) =>
                    DocumentAccessResult.Allow(resolved),
                AccessEvaluationOutcome.Denied => Denied(),
                AccessEvaluationOutcome.PatientNotFound => DocumentAccessResult.MissingPatient(),
                AccessEvaluationOutcome.EncounterNotFound => DocumentAccessResult.MissingEncounter(),
                _ => DocumentAccessResult.Unavailable()
            };
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested && ex.StatusCode == StatusCode.PermissionDenied)
        {
            return Denied();
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Clinical access evaluation failed with {StatusCode}.", ex.StatusCode);
            return DocumentAccessResult.Unavailable();
        }
    }

    public async Task<DocumentScopeQueryResult> GetAuthorizedScopeAsync(
        Guid actorAccountId, Guid tenantId, OrgRole actorRole, CancellationToken cancellationToken = default)
    {
        var client = new ClinicalAccessService.ClinicalAccessServiceClient(transport.Channel);
        try
        {
            using var call = client.GetAuthorizedPatientScopeAsync(new GetAuthorizedPatientScopeRequest
            {
                TenantId = tenantId.ToString("D"),
                ActorAccountId = actorAccountId.ToString("D"),
                ClaimedRole = actorRole.ToString(),
                Capability = ClinicalAccessCapability.DocumentsReadStudy
            }, transport.Call(cancellationToken));
            return MapScope(actorRole, await call.ResponseAsync);
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested && ex.StatusCode == StatusCode.PermissionDenied)
        {
            return DocumentScopeQueryResult.Denied();
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested && ex.StatusCode == StatusCode.ResourceExhausted)
        {
            return DocumentScopeQueryResult.LimitExceeded();
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Clinical access scope failed with {StatusCode}.", ex.StatusCode);
            return DocumentScopeQueryResult.Unavailable();
        }
    }

    private static DocumentScopeQueryResult MapScope(OrgRole role, GetAuthorizedPatientScopeResponse reply)
    {
        var ids = new HashSet<Guid>();
        if (reply.MaxScopeLimit <= 0 || reply.AllowedPatientIds.Count > reply.MaxScopeLimit)
        {
            return DocumentScopeQueryResult.Unavailable();
        }

        foreach (var raw in reply.AllowedPatientIds)
        {
            if (!Guid.TryParseExact(raw, "D", out var id) || id == Guid.Empty || !ids.Add(id))
            {
                return DocumentScopeQueryResult.Unavailable();
            }
        }

        return reply.ScopeKind switch
        {
            AuthorizedScopeKind.RestrictedPatientSet when ids.Count > 0 => DocumentScopeQueryResult.ForLinkedActor(ids),
            AuthorizedScopeKind.Empty when ids.Count == 0 => DocumentScopeQueryResult.ForLinkedActor(ids),
            _ => DocumentScopeQueryResult.Unavailable()
        };
    }

    private static DocumentAccessResult Denied() =>
        DocumentAccessResult.Deny("FORBIDDEN_CLINICAL_ACCESS", "El actor no tiene acceso clínico vigente.");

    private static bool ValidBasis(OrgRole role, AccessBasis basis) => role switch
    {
        OrgRole.ESPECIALISTA => basis is AccessBasis.PrimarySpecialist or AccessBasis.TreatingSpecialist,
        OrgRole.AUXILIAR => basis == AccessBasis.AuxiliarLinkedSpecialist,
        _ => false
    };
}
