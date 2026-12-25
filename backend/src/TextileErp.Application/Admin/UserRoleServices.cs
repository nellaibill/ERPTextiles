using System.Linq.Expressions;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Auth;
using TextileErp.Application.Common;
using TextileErp.Domain;

namespace TextileErp.Application.Admin;

public record UserDto(long Id, string Username, string FullName, long RoleId, string? RoleName, List<long> BranchIds,
    long DefaultBranchId, bool IsActive, DateTime? LastLoginAt, string? Password, uint Version) : IVersioned;

public class UserValidator : AbstractValidator<UserDto>
{
    public UserValidator()
    {
        RuleFor(x => x.Username).NotEmpty().MaximumLength(50).Matches("^[A-Za-z0-9._-]+$")
            .WithMessage("Use letters, numbers, dot, dash or underscore.");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RoleId).GreaterThan(0).WithMessage("Choose a role.");
    }
}

public class UserService(IAppDbContext db, IEnumerable<IValidator<UserDto>> validators, IPasswordHasher<User> hasher, ICurrentUser current,
    AllBiz.Licensing.LicenceService licence)
    : CrudService<User, UserDto>(db, validators)
{
    protected override string EntityName => "User";
    protected override IQueryable<User> ReadQuery => Db.Set<User>().AsNoTracking().Include(u => u.Role);
    protected override Expression<Func<User, UserDto>> Projection => u =>
        new UserDto(u.Id, u.Username, u.FullName, u.RoleId, u.Role!.Name, u.BranchIds, u.DefaultBranchId, u.IsActive, u.LastLoginAt, null, u.Version);
    protected override IQueryable<User> Search(IQueryable<User> q, string t) =>
        q.Where(u => EF.Functions.ILike(u.Username, $"%{t}%") || EF.Functions.ILike(u.FullName, $"%{t}%"));
    protected override IQueryable<User> Order(IQueryable<User> q) => q.OrderBy(u => u.Username);

    protected override async Task ApplyAsync(User u, UserDto dto, bool isNew, CancellationToken ct)
    {
        var username = dto.Username.Trim().ToLowerInvariant();
        await EnsureUniqueAsync(x => x.Username == username, u.Id, nameof(dto.Username), "This username is taken.", ct);
        if (u.Id == current.UserId && !dto.IsActive) throw new DomainException("You cannot disable your own account.");
        // A new login, or one switched back on, needs room in the plan (Silver: 2 logins).
        if (dto.IsActive && (isNew || !u.IsActive))
            licence.RequireRoomForLogin(await Db.Set<User>().CountAsync(x => x.IsActive && x.Id != u.Id, ct));

        u.Username = username;
        u.FullName = dto.FullName.Trim();
        u.RoleId = dto.RoleId;
        u.BranchIds = dto.BranchIds ?? [];
        u.DefaultBranchId = dto.DefaultBranchId;
        u.IsActive = dto.IsActive;

        if (isNew || !string.IsNullOrEmpty(dto.Password))
        {
            if (isNew && string.IsNullOrEmpty(dto.Password)) throw new DomainException("Set a password for the new user.");
            PasswordRules.Check(dto.Password);
            u.PasswordHash = hasher.HashPassword(u, dto.Password!);
            u.MustChangePassword = true; // the user picks their own password at first sign-in
        }
    }

    protected override Task BeforeDeleteAsync(User u, CancellationToken ct) =>
        u.Id == current.UserId ? throw new DomainException("You cannot delete your own account.") : Task.CompletedTask;
}

public record RoleDto(long Id, string Name, string? Description, List<string> Permissions, bool IsSystem, uint Version) : IVersioned;

public class RoleValidator : AbstractValidator<RoleDto>
{
    public RoleValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
}

public class RoleService(IAppDbContext db, IEnumerable<IValidator<RoleDto>> validators) : CrudService<Role, RoleDto>(db, validators)
{
    protected override string EntityName => "Role";
    protected override Expression<Func<Role, RoleDto>> Projection => r => new RoleDto(r.Id, r.Name, r.Description, r.Permissions, r.IsSystem, r.Version);
    protected override IQueryable<Role> Search(IQueryable<Role> q, string t) => q.Where(r => EF.Functions.ILike(r.Name, $"%{t}%"));
    protected override IQueryable<Role> Order(IQueryable<Role> q) => q.OrderBy(r => r.Name);

    protected override async Task ApplyAsync(Role r, RoleDto dto, bool isNew, CancellationToken ct)
    {
        if (r.IsSystem && r.Permissions.Contains(Permissions.All))
            throw new DomainException("The Administrator role cannot be changed.");
        await EnsureUniqueAsync(x => x.Name == dto.Name.Trim(), r.Id, nameof(dto.Name), "A role with this name exists.", ct);
        var known = Permissions.Every.ToHashSet();
        r.Name = dto.Name.Trim();
        r.Description = dto.Description;
        r.Permissions = (dto.Permissions ?? []).Where(known.Contains).Distinct().ToList();
    }

    protected override Task BeforeDeleteAsync(Role r, CancellationToken ct) =>
        r.IsSystem ? throw new DomainException("System roles cannot be deleted.") : Task.CompletedTask;
}
