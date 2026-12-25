using AllBiz.Licensing;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Api.Infrastructure;

/// <summary>Turns exceptions into RFC 9457 ProblemDetails responses the UI can show.</summary>
public class AppExceptionHandler(IProblemDetailsService problems, ILogger<AppExceptionHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, title, errors) = ex switch
        {
            ValidationException v => (400, "Please correct the highlighted fields.",
                v.Errors.GroupBy(e => Camel(e.PropertyName)).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray())),
            DomainException d => (400, d.Message, null),
            NotFoundException n => (404, n.Message, null),
            AuthException a => (401, a.Message, null),
            ForbiddenException f => (403, f.Message, null),
            LicenceRefusedException l => (403, l.Message, null),
            DbUpdateConcurrencyException => (409, "Someone else changed this record. Reload it and try again.", null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } dup }
                when dup.ConstraintName?.EndsWith("_doc_no") == true =>
                (409, "This document number is already used. Give each series its own prefix in Admin → Number series, then post again.", null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg } =>
                (409, $"A record with the same value already exists ({pg.ConstraintName}).", null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } =>
                (409, "This record is linked to other records and cannot be changed this way.", null),
            _ => (500, "Something went wrong. The error has been logged.", (Dictionary<string, string[]>?)null),
        };

        if (status == 500) log.LogError(ex, "Unhandled error on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);

        ctx.Response.StatusCode = status;
        var pd = new ProblemDetails { Status = status, Title = title };
        if (errors is not null) pd.Extensions["errors"] = errors;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = ctx, ProblemDetails = pd, Exception = ex });
    }

    private static string Camel(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
