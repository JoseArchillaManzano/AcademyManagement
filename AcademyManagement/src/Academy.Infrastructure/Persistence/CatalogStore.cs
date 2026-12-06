using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record CatalogSubject(Guid Id, string Name, bool IsActive, uint Version);
public sealed record CatalogService(Guid Id, string Name, string? Description, bool IsActive, uint Version);
public sealed record CatalogLevel(Guid Id, string Name, LevelCategory Category, bool IsActive, uint Version);
public sealed record CatalogView(List<CatalogSubject> Subjects, List<CatalogService> Services, List<CatalogLevel> Levels);
public sealed record ServiceRateRow(decimal Price, DateOnly From, DateOnly? To);

public sealed partial class AcademyStore
{
    private const string ManageCatalog = "catalog.manage";

    public Task<CatalogView> CatalogAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, false, async db =>
        {
            var subjects = await db.Set<Subject>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Name)
                .Select(x => new CatalogSubject(x.Id, x.Name, x.IsActive, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var services = await db.Set<TeachingService>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Name)
                .Select(x => new CatalogService(x.Id, x.Name, x.Description, x.IsActive, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var levels = await db.Set<EducationLevel>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Category)
                .ThenBy(x => x.Name)
                .Select(x => new CatalogLevel(x.Id, x.Name, x.Category, x.IsActive, EF.Property<uint>(x, "Version")))
                .ToListAsync(token);
            return new CatalogView(subjects, services, levels);
        }, token);

    public Task<Guid> AddSubjectAsync(string actor, Guid academy, string name, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            name = AcademicName(name);
            var subject = new Subject { AcademyId = academy, Name = name, NormalizedName = name.Normalize().ToUpperInvariant() };
            db.Add(subject);
            await db.SaveChangesAsync(token);
            return subject.Id;
        }, token);

    public Task<Guid> AddServiceAsync(string actor, Guid academy, string name, string description, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            name = AcademicName(name);
            description = description.Trim();
            if (description.Length > 500) throw new ArgumentException("Invalid service description.");
            var service = new TeachingService
            {
                AcademyId = academy, Name = name, NormalizedName = name.Normalize().ToUpperInvariant(),
                Description = description.Length == 0 ? null : description
            };
            db.Add(service);
            await db.SaveChangesAsync(token);
            return service.Id;
        }, token);

    public Task<bool> UpdateSubjectAsync(string actor, Guid academy, Guid id, uint version, string name, bool active,
        CancellationToken token) =>
        UpdateCatalogAsync<Subject>(actor, academy, id, version, "subject.updated", item =>
        {
            item.Name = AcademicName(name);
            item.NormalizedName = item.Name.Normalize().ToUpperInvariant();
            item.IsActive = active;
        }, token);

    public Task<bool> UpdateServiceAsync(string actor, Guid academy, Guid id, uint version, string name,
        string description, bool active, CancellationToken token) =>
        UpdateCatalogAsync<TeachingService>(actor, academy, id, version, "service.updated", item =>
        {
            description = description.Trim();
            if (description.Length > 500) throw new ArgumentException("Invalid service description.");
            item.Name = AcademicName(name);
            item.NormalizedName = item.Name.Normalize().ToUpperInvariant();
            item.Description = description.Length == 0 ? null : description;
            item.IsActive = active;
        }, token);

    public Task<bool> UpdateEducationLevelAsync(string actor, Guid academy, Guid id, uint version,
        string name, LevelCategory category, bool active, CancellationToken token) =>
        UpdateCatalogAsync<EducationLevel>(actor, academy, id, version, "education_level.updated", item =>
        {
            if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
            item.Name = AcademicName(name);
            item.Category = category;
            item.IsActive = active;
        }, token);

    private Task<bool> UpdateCatalogAsync<T>(string actor, Guid academy, Guid id, uint version, string action,
        Action<T> change, CancellationToken token) where T : class =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            var item = await db.Set<T>().SingleOrDefaultAsync(x => EF.Property<Guid>(x, "Id") == id, token)
                ?? throw new UnauthorizedAccessException();
            if (db.Entry(item).Property<uint>("Version").CurrentValue != version)
                throw new DbUpdateConcurrencyException();
            change(item);
            if (!db.ChangeTracker.HasChanges()) return false;
            var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
            db.Audit.Add(new()
            {
                AcademyId = academy, ProfileId = profile, ActorId = actor, SubjectId = id.ToString(), Action = action
            });
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<List<ServiceRateRow>> ServiceRatesAsync(string actor, Guid academy, Guid service, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, false, async db =>
        {
            if (!await db.Set<TeachingService>().AnyAsync(s => s.Id == service, token)) throw new UnauthorizedAccessException();
            return await db.Set<HourlyRate>().Where(r => r.TeachingServiceId == service).OrderByDescending(r => r.ValidFrom)
                .Select(r => new ServiceRateRow(r.PricePerHour, r.ValidFrom, r.ValidTo)).ToListAsync(token);
        }, token);

    public Task<bool> AddServiceRateAsync(string actor, Guid academy, Guid service, decimal price,
        DateOnly from, DateOnly? to, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            if (price < 0 || price > 99999999.9999m || decimal.Round(price, 4) != price || to <= from)
                throw new ArgumentException("Invalid service rate.");
            if (!await db.Set<TeachingService>().AnyAsync(s => s.Id == service && s.IsActive, token))
                throw new UnauthorizedAccessException();

            var overlaps = await db.Set<HourlyRate>().Where(r => r.TeachingServiceId == service &&
                (r.ValidTo == null || r.ValidTo > from) && (to == null || r.ValidFrom < to)).ToListAsync(token);
            if (overlaps.Count == 1 && overlaps[0].ValidFrom == from && overlaps[0].ValidTo == to &&
                overlaps[0].PricePerHour == price) return false;
            if (overlaps.Count == 1 && overlaps[0].ValidTo == null && overlaps[0].ValidFrom < from)
                overlaps[0].ValidTo = from;
            else if (overlaps.Count > 0)
                throw new ArgumentException("Overlapping service rate.");

            db.Add(new HourlyRate { AcademyId = academy, TeachingServiceId = service, PricePerHour = price,
                ValidFrom = from, ValidTo = to });
            var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
            db.Audit.Add(new()
            {
                AcademyId = academy, ProfileId = profile, ActorId = actor, SubjectId = service.ToString(),
                Action = "service.rate_added"
            });
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}
