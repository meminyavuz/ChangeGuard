using System.Globalization;
using System.Text;
using ChangeGuard.CatalogService.Domain;
using ChangeGuard.CatalogService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChangeGuard.CatalogService.Controllers;

/// <summary>Learns from the queries of a database which service uses which columns. Nothing is ever removed by it.</summary>
[ApiController]
[Authorize(Roles = AssetsController.AdminRole)]
[Route("api/usage-imports")]
public class UsageImportsController(CatalogDbContext db) : ControllerBase
{
    private static readonly AssetType[] NotServices = [AssetType.Table, AssetType.View, AssetType.Database];

    [HttpPost("preview")]
    public async Task<ActionResult<UsageImportPreview>> Preview(UsageImportRequest request)
    {
        if (!CheckEntries(request))
        {
            return ValidationProblem(ModelState);
        }

        var tables = await FindTablesAsync(request.Database);
        var decided = await db.DatabaseUsers.AsNoTracking()
            .Where(u => u.Database == request.Database)
            .ToDictionaryAsync(u => u.Name, u => u.AssetId);
        var services = await db.Assets.AsNoTracking()
            .Where(a => !NotServices.Contains(a.Type))
            .OrderBy(a => a.NormalizedName)
            .Select(a => new AssetName(a.Id, a.Name))
            .ToListAsync();
        var byId = services.ToDictionary(s => s.Id);
        var bySimilarName = services.ToLookup(s => Simplify(s.Name));

        var users = request.Usages
            .Where(u => tables.ContainsKey(KeyOf(u)))
            .GroupBy(u => u.User)
            .OrderBy(u => u.Key, StringComparer.Ordinal)
            .Select(user =>
            {
                var isDecided = decided.TryGetValue(user.Key, out var assetId);
                var similar = bySimilarName[Simplify(user.Key)].Take(2).ToList();
                return new ObservedUser(
                    user.Key,
                    isDecided,
                    assetId is { } id ? byId.GetValueOrDefault(id) : null,
                    // With two similar names it would only be a guess.
                    !isDecided && similar.Count == 1 && Simplify(user.Key).Length > 0 ? similar[0] : null,
                    [.. user.Select(u => new UsedTable(tables[KeyOf(u)].Id, tables[KeyOf(u)].Name, u.Columns, u.Unknown))]);
            })
            .ToList();
        return new UsageImportPreview(
            await db.Assets.Where(a => a.ImportedFrom != null).Select(a => a.ImportedFrom!).Distinct().Order().ToListAsync(),
            users,
            [.. request.Usages.Where(u => !tables.ContainsKey(KeyOf(u))).Select(KeyOf).Distinct().Order(StringComparer.Ordinal)]);
    }

    [HttpPost]
    public async Task<ActionResult<UsageImportResponse>> Import(UsageImportRequest request)
    {
        if (!CheckEntries(request))
        {
            return ValidationProblem(ModelState);
        }

        var tables = await FindTablesAsync(request.Database);
        var usages = request.Usages.Where(u => tables.ContainsKey(KeyOf(u))).ToList();
        var decisions = (request.Users ?? []).ToDictionary(u => u.Name);
        var undecided = usages.Select(u => u.User).Where(u => !decisions.ContainsKey(u)).Distinct().ToList();
        if (tables.Count == 0 || undecided.Count > 0)
        {
            // Leaving somebody out in silence would make a used column look unused.
            ModelState.AddModelError(
                nameof(request.Users),
                tables.Count == 0
                    ? "Import the tables of this database first."
                    : $"It is not decided what these users are: {string.Join(", ", undecided)}.");
            return ValidationProblem(ModelState);
        }

        var services = await DecideAsync(request.Database, decisions);
        if (services is null)
        {
            ModelState.AddModelError(nameof(request.Users), "An asset does not exist, or it is not a service.");
            return ValidationProblem(ModelState);
        }

        var takenAt = request.TakenAt!.Value.ToUniversalTime();
        takenAt = takenAt < DateTimeOffset.UtcNow ? takenAt : DateTimeOffset.UtcNow;
        var (dependencies, columns) = await ObserveAsync(usages, tables, services, takenAt);
        var statistics = await db.QueryStatistics.FindAsync(request.Database);
        if (statistics is null)
        {
            db.QueryStatistics.Add(new QueryStatistics(request.Database, request.Since?.ToUniversalTime(), takenAt));
        }
        else
        {
            statistics.Renew(request.Since?.ToUniversalTime(), takenAt);
        }

        var used = services.Values.Where(s => s is not null).Select(s => new AssetName(s!.Id, s.Name)).Distinct().ToList();
        if (dependencies + columns > 0 || db.ChangeTracker.Entries<DatabaseUser>().Any(u => u.State != EntityState.Unchanged))
        {
            db.AddEvent("dependency.imported", User.ToEventActor(), new UsagesImported(
                request.Database,
                [.. services.OrderBy(s => s.Key, StringComparer.Ordinal)
                    .Select(s => new ImportedUser(s.Key, s.Value?.Id, s.Value?.Name))],
                dependencies, columns));
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation
        })
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: "A service with one of the new names already exists, or the catalog was changed at the same time.");
        }

        return new UsageImportResponse(dependencies, columns, used);
    }

    private bool CheckEntries(UsageImportRequest request)
    {
        if (request.Usages.Any(u => u is null || u.Columns.Any(c => string.IsNullOrEmpty(c) || c.Length > AssetColumn.NameMaxLength))
            || request.Usages.DistinctBy(u => (u.User, u.Schema, u.Name)).Count() < request.Usages.Length)
        {
            ModelState.AddModelError(nameof(request.Usages), "An entry is empty or repeated.");
        }

        if (request.Users?.Any(u => u is null || (u.AssetId is not null && u.NewService is not null)) == true
            || request.Users?.DistinctBy(u => u.Name).Count() < request.Users?.Length)
        {
            ModelState.AddModelError(nameof(request.Users), "An entry is empty, repeated or names two services.");
        }

        return ModelState.IsValid;
    }

    private static string KeyOf(ObservedUsage usage) => $"{usage.Schema}.{usage.Name}";

    private Task<Dictionary<string, AssetName>> FindTablesAsync(string database) =>
        db.Assets
            .Where(a => a.ImportedFrom == database)
            .ToDictionaryAsync(a => a.ImportedAs!, a => new AssetName(a.Id, a.Name));

    /// <returns>The service of every user, or null when a chosen asset cannot be one.</returns>
    private async Task<Dictionary<string, Asset?>?> DecideAsync(string database, Dictionary<string, UserDecision> decisions)
    {
        var chosen = decisions.Values.Where(d => d.AssetId is not null).Select(d => d.AssetId!.Value).Distinct().ToList();
        var assets = await db.Assets
            .Where(a => chosen.Contains(a.Id) && !NotServices.Contains(a.Type))
            .ToDictionaryAsync(a => a.Id);
        if (assets.Count < chosen.Count)
        {
            return null;
        }

        var known = await db.DatabaseUsers.Where(u => u.Database == database).ToDictionaryAsync(u => u.Name);
        // Several users can belong to the same new service, for example one that only reads.
        var created = new Dictionary<string, Asset>();
        var services = new Dictionary<string, Asset?>();
        foreach (var (user, decision) in decisions)
        {
            var service = decision.AssetId is { } id ? assets[id] : null;
            if (decision.NewService is { } wanted && !created.TryGetValue(Asset.Normalize(wanted.Name), out service))
            {
                service = new Asset(wanted.Name, AssetType.Service, wanted.OwnerTeam);
                created.Add(service.NormalizedName, service);
                db.Assets.Add(service);
                db.AddEvent("asset.created", User.ToEventActor(), new AssetEvent(
                    service.Id, service.Name, service.Type, service.OwnerTeam));
            }

            services.Add(user, service);
            if (known.TryGetValue(user, out var old))
            {
                old.AssetId = service?.Id;
            }
            else
            {
                db.DatabaseUsers.Add(new DatabaseUser(database, user, service?.Id));
            }
        }

        return services;
    }

    private async Task<(int Dependencies, int Columns)> ObserveAsync(
        List<ObservedUsage> usages, Dictionary<string, AssetName> tables, Dictionary<string, Asset?> services, DateTimeOffset takenAt)
    {
        var serviceIds = services.Values.Where(s => s is not null).Select(s => s!.Id).Distinct().ToList();
        var dependencies = (await db.AssetDependencies
            .Where(d => serviceIds.Contains(d.AssetId))
            .ToListAsync())
            .ToDictionary(d => (d.AssetId, d.DependsOnId));
        var columns = await db.ObservedColumns
            .Where(c => serviceIds.Contains(c.AssetId))
            .ToDictionaryAsync(c => (c.AssetId, c.DependsOnId, c.Name));

        var (addedDependencies, addedColumns) = (0, 0);
        foreach (var usage in usages)
        {
            if (services[usage.User] is not { } service)
            {
                continue;
            }

            var table = tables[KeyOf(usage)].Id;
            if (dependencies.TryGetValue((service.Id, table), out var dependency))
            {
                dependency.KeepAfterSync();
            }
            else
            {
                dependency = AssetDependency.Observed(service.Id, table);
                dependencies.Add((service.Id, table), dependency);
                db.AssetDependencies.Add(dependency);
                addedDependencies++;
            }

            // A query without any column still uses the table, and nobody knows what for.
            var isUnknown = usage.Unknown || usage.Columns.Length == 0;
            foreach (var name in isUnknown ? usage.Columns.Append(ObservedColumn.Unknown) : usage.Columns)
            {
                if (columns.TryGetValue((service.Id, table, name), out var column))
                {
                    column.SeenAt(takenAt);
                    continue;
                }

                column = new ObservedColumn(service.Id, table, name, takenAt);
                columns.Add((service.Id, table, name), column);
                db.ObservedColumns.Add(column);
                addedColumns++;
            }
        }

        return (addedDependencies, addedColumns);
    }

    /// <summary>"order_service", "OrderService" and "Order servisi" become "order".</summary>
    private static string Simplify(string name)
    {
        var letters = name.ToLowerInvariant().Replace('ı', 'i').Normalize(NormalizationForm.FormD)
            .Where(c => char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
        var simple = string.Concat(letters);
        foreach (var ending in new[] { "user", "service", "servisi", "servis", "svc", "app" })
        {
            simple = simple.EndsWith(ending) ? simple[..^ending.Length] : simple;
        }

        return simple;
    }
}
