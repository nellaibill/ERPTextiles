using System.Linq.Expressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Common;

/// <summary>Paging and filtering for list screens. <see cref="Type"/> is a free filter each service interprets (e.g. Customer/Supplier).</summary>
public record PageQuery(int Page = 1, int PageSize = 20, string? Search = null, bool? Active = null, string? Type = null);

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>DTOs that carry the row version for optimistic concurrency.</summary>
public interface IVersioned
{
    uint Version { get; }
}

public interface ICrudService<TDto>
{
    Task<PagedResult<TDto>> ListAsync(PageQuery query, CancellationToken ct);
    Task<TDto> GetAsync(long id, CancellationToken ct);
    Task<TDto> CreateAsync(TDto dto, CancellationToken ct);
    Task<TDto> UpdateAsync(long id, TDto dto, CancellationToken ct);
    Task DeleteAsync(long id, CancellationToken ct);
}

/// <summary>
/// Shared list/get/create/update/delete for master data. Subclasses supply the projection,
/// the search filter and how a DTO is applied to the entity.
/// </summary>
public abstract class CrudService<TEntity, TDto>(IAppDbContext db, IEnumerable<IValidator<TDto>> validators)
    : ICrudService<TDto> where TEntity : Entity, new()
{
    protected IAppDbContext Db { get; } = db;
    protected abstract string EntityName { get; }
    protected abstract Expression<Func<TEntity, TDto>> Projection { get; }
    protected abstract IQueryable<TEntity> Search(IQueryable<TEntity> q, string term);
    protected abstract Task ApplyAsync(TEntity entity, TDto dto, bool isNew, CancellationToken ct);

    protected virtual IQueryable<TEntity> ReadQuery => Db.Set<TEntity>().AsNoTracking();
    protected virtual IQueryable<TEntity> WriteQuery => Db.Set<TEntity>();
    protected virtual IQueryable<TEntity> Order(IQueryable<TEntity> q) => q.OrderBy(x => x.Id);
    protected virtual IQueryable<TEntity> Filter(IQueryable<TEntity> q, PageQuery p) => q;
    protected virtual Task BeforeDeleteAsync(TEntity entity, CancellationToken ct) => Task.CompletedTask;

    public virtual async Task<PagedResult<TDto>> ListAsync(PageQuery p, CancellationToken ct)
    {
        var q = Filter(ReadQuery, p);
        if (!string.IsNullOrWhiteSpace(p.Search)) q = Search(q, p.Search.Trim());
        if (p.Active is { } active && typeof(TEntity).GetProperty("IsActive") is not null)
            q = q.Where(x => EF.Property<bool>(x, "IsActive") == active);

        var page = Math.Max(1, p.Page);
        var size = Math.Clamp(p.PageSize, 1, 500);
        var total = await q.CountAsync(ct);
        var items = await Order(q).Skip((page - 1) * size).Take(size).Select(Projection).ToListAsync(ct);
        return new PagedResult<TDto>(items, total, page, size);
    }

    public virtual async Task<TDto> GetAsync(long id, CancellationToken ct) =>
        await ReadQuery.Where(x => x.Id == id).Select(Projection).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(EntityName, id);

    public virtual async Task<TDto> CreateAsync(TDto dto, CancellationToken ct)
    {
        await ValidateAsync(dto, ct);
        var entity = new TEntity();
        await ApplyAsync(entity, dto, true, ct);
        Db.Set<TEntity>().Add(entity);
        await Db.SaveChangesAsync(ct);
        return await GetAsync(entity.Id, ct);
    }

    public virtual async Task<TDto> UpdateAsync(long id, TDto dto, CancellationToken ct)
    {
        await ValidateAsync(dto, ct);
        var entity = await WriteQuery.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException(EntityName, id);
        if (dto is IVersioned { Version: > 0 } v && entity is AuditableEntity)
            Db.Entry(entity).Property(nameof(AuditableEntity.Version)).OriginalValue = v.Version;
        await ApplyAsync(entity, dto, false, ct);
        await Db.SaveChangesAsync(ct);
        return await GetAsync(entity.Id, ct);
    }

    public virtual async Task DeleteAsync(long id, CancellationToken ct)
    {
        var entity = await WriteQuery.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException(EntityName, id);
        await BeforeDeleteAsync(entity, ct);
        Db.Set<TEntity>().Remove(entity);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new DomainException($"This {EntityName.ToLowerInvariant()} is in use and cannot be deleted. Mark it inactive instead.");
        }
    }

    protected async Task ValidateAsync(TDto dto, CancellationToken ct)
    {
        foreach (var v in validators)
        {
            var result = await v.ValidateAsync(dto, ct);
            if (!result.IsValid) throw new ValidationException(result.Errors);
        }
    }

    /// <summary>Throws a validation error when another row already uses the value.</summary>
    protected async Task EnsureUniqueAsync(Expression<Func<TEntity, bool>> clash, long id, string field, string message, CancellationToken ct)
    {
        if (await Db.Set<TEntity>().Where(clash).AnyAsync(x => x.Id != id, ct))
            throw new ValidationException([new FluentValidation.Results.ValidationFailure(field, message)]);
    }
}
