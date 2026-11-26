using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.Ports;

public interface IDocumentAccessControlPort
{
    Task<DocumentAccessResult> EvaluateDocumentAccessAsync(
        Guid actorAccountId,
        Guid tenantId,
        OrgRole actorRole,
        Guid patientId,
        Guid? recordId,
        Guid? encounterId,
        DocumentAccessOperation operation,
        CancellationToken cancellationToken = default);

    Task<DocumentScopeQueryResult> GetAuthorizedScopeAsync(
        Guid actorAccountId,
        Guid tenantId,
        OrgRole actorRole,
        CancellationToken cancellationToken = default);
}
