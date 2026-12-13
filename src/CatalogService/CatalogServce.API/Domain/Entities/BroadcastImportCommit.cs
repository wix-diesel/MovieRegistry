namespace MovieRegistry.Catalog.API.Domain.Entities;

internal sealed class BroadcastImportCommit
{
    internal Guid TaskId { get; set; }
    internal string Outcome { get; set; } = string.Empty;
}
