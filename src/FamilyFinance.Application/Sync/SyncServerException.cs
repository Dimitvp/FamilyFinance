using System.Net;

namespace FamilyFinance.Application.Sync;

/// <summary>The sync server answered, but refused the request.</summary>
public class SyncServerException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}
