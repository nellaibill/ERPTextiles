namespace TextileErp.Domain;

public abstract class Entity
{
    public long Id { get; set; }
}

/// <summary>Entity with audit columns and optimistic concurrency (mapped to PostgreSQL xmin).</summary>
public abstract class AuditableEntity : Entity
{
    public DateTime CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>A business rule was broken. Shown to the user as-is.</summary>
public class DomainException(string message) : Exception(message);

public class NotFoundException(string entity, object key) : Exception($"{entity} '{key}' was not found.");

public class ForbiddenException(string message = "You do not have permission to do this.") : Exception(message);

public static class Money
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static decimal R3(decimal v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);
}
