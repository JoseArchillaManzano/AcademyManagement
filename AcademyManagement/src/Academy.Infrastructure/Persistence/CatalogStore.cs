using Academy.Domain.Billing;
using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record CatalogSubject(Guid Id, string Name, bool IsActive, uint Version);
public sealed record CatalogService(Guid Id, string Name, string? Description, bool IsActive, uint Version);
public sealed record CatalogLevel(Guid Id, string Name, LevelCategory Category, bool IsActive, uint Version);
public sealed record CatalogView(List<CatalogSubject> Subjects, List<CatalogService> Services, List<CatalogLevel> Levels,
    string Currency, IReadOnlyDictionary<Guid, List<decimal>> CurrentRates);
public sealed record ServiceRateRow(Guid Id, decimal Price, DateOnly From, DateOnly? To, uint Version, bool Archived, bool Used);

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
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var rates = await db.Set<HourlyRate>().Where(rate => !rate.IsArchived && rate.ValidFrom <= today &&
                    (rate.ValidTo == null || rate.ValidTo > today))
                .Select(rate => new { rate.TeachingServiceId, rate.PricePerHour }).ToListAsync(token);
            return new CatalogView(subjects, services, levels, await BillingCurrencyAsync(db, token),
                rates.GroupBy(rate => rate.TeachingServiceId).ToDictionary(group => group.Key, group => group.Select(rate => rate.PricePerHour).ToList()));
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
            var issuedDates = await IssuedServiceLines(db, service).Select(l => l.SessionDate).Distinct().ToListAsync(token);
            var rows = await db.Set<HourlyRate>().Where(r => r.TeachingServiceId == service)
                .OrderBy(r => r.IsArchived).ThenByDescending(r => r.ValidFrom)
                .Select(r => new ServiceRateRow(r.Id, r.PricePerHour, r.ValidFrom, r.ValidTo,
                    EF.Property<uint>(r, "Version"), r.IsArchived, false)).ToListAsync(token);
            return rows.Select(r => r with { Used = !r.Archived && issuedDates.Any(d => d >= r.From && (r.To == null || d < r.To)) })
                .ToList();
        }, token);

    public Task<bool> AddServiceRateAsync(string actor, Guid academy, Guid service, decimal price,
        DateOnly from, DateOnly? to, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            ValidateServiceRate(price, from, to);
            await RequireActiveServiceAsync(db, service, token);
            var overlaps = await OverlappingServiceRates(db, service, from, to, null).ToListAsync(token);
            if (overlaps.Count == 1 && overlaps[0].ValidFrom == from && overlaps[0].ValidTo == to &&
                overlaps[0].PricePerHour == price) return false;

            var previous = overlaps.Count == 1 && overlaps[0].ValidTo == null && overlaps[0].ValidFrom < from
                ? overlaps[0] : null;
            if (overlaps.Count > 0 && previous is null)
                throw OverlappingRate();

            await ProtectServiceRateRangesAsync(db, service, token, (from, previous is null ? to : null));
            if (previous is not null) previous.ValidTo = from;
            db.Add(new HourlyRate { AcademyId = academy, TeachingServiceId = service, PricePerHour = price,
                ValidFrom = from, ValidTo = to });
            await AddGroupAuditAsync(db, actor, service, "service.rate_added", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> UpdateServiceRateAsync(string actor, Guid academy, Guid service, Guid id, uint version,
        decimal price, DateOnly from, DateOnly? to, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            ValidateServiceRate(price, from, to);
            await RequireActiveServiceAsync(db, service, token);
            var rate = await LoadServiceRateAsync(db, service, id, version, token);
            if (rate.PricePerHour == price && rate.ValidFrom == from && rate.ValidTo == to) return false;
            if (await OverlappingServiceRates(db, service, from, to, id).AnyAsync(token))
                throw OverlappingRate();

            await ProtectServiceRateRangesAsync(db, service, token, (rate.ValidFrom, rate.ValidTo), (from, to));
            rate.IsArchived = true;
            await db.SaveChangesAsync(token);
            db.Add(new HourlyRate { AcademyId = academy, TeachingServiceId = service, PricePerHour = price,
                ValidFrom = from, ValidTo = to });
            await AddGroupAuditAsync(db, actor, id, "service.rate_replaced", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task ArchiveServiceRateAsync(string actor, Guid academy, Guid service, Guid id, uint version, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCatalog, true, async db =>
        {
            var rate = await LoadServiceRateAsync(db, service, id, version, token);
            await ProtectServiceRateRangesAsync(db, service, token, (rate.ValidFrom, rate.ValidTo));
            rate.IsArchived = true;
            await AddGroupAuditAsync(db, actor, id, "service.rate_archived", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static void ValidateServiceRate(decimal price, DateOnly from, DateOnly? to)
    {
        if (from == default || price < 0 || price > 99999999.9999m || decimal.Round(price, 4) != price || to <= from)
            throw new CatalogRateException("Revisa el importe y las fechas de vigencia.");
    }

    private static CatalogRateException OverlappingRate() =>
        new("La vigencia coincide con otra tarifa. Edita la existente si es una corrección o indica otra fecha de inicio.");

    private static IQueryable<HourlyRate> OverlappingServiceRates(BusinessDb db, Guid service, DateOnly from,
        DateOnly? to, Guid? excluding) =>
        db.Set<HourlyRate>().Where(r => !r.IsArchived && r.TeachingServiceId == service && r.Id != excluding &&
            (r.ValidTo == null || r.ValidTo > from) && (to == null || r.ValidFrom < to));

    private static IQueryable<ChargeLine> IssuedServiceLines(BusinessDb db, Guid service) =>
        db.Set<MonthlyCharge>().Where(c => c.Status == MonthlyChargeStatus.Issued)
            .SelectMany(c => c.Lines.Where(l => l.TeachingServiceId == service));

    private static async Task RequireActiveServiceAsync(BusinessDb db, Guid service, CancellationToken token)
    {
        var active = await db.Set<TeachingService>().Where(s => s.Id == service).Select(s => (bool?)s.IsActive).SingleOrDefaultAsync(token);
        if (active is null) throw new UnauthorizedAccessException();
        if (active == false) throw new CatalogRateException("Activa el servicio antes de guardar una tarifa.");
    }

    private static async Task<HourlyRate> LoadServiceRateAsync(BusinessDb db, Guid service, Guid id, uint version, CancellationToken token)
    {
        var rate = await db.Set<HourlyRate>().SingleOrDefaultAsync(r => r.TeachingServiceId == service && r.Id == id, token)
            ?? throw new UnauthorizedAccessException();
        if (rate.IsArchived || db.Entry(rate).Property<uint>("Version").CurrentValue != version)
            throw new DbUpdateConcurrencyException();
        return rate;
    }

    private static async Task ProtectServiceRateRangesAsync(BusinessDb db, Guid service, CancellationToken token,
        params (DateOnly From, DateOnly? To)[] ranges)
    {
        foreach (var range in ranges)
        {
            if (await IssuedServiceLines(db, service).AnyAsync(l => l.SessionDate >= range.From &&
                (range.To == null || l.SessionDate < range.To), token))
                throw new CatalogRateException("La vigencia afecta a cuotas emitidas. Conserva la tarifa anterior y añade otra con vigencia posterior.");
        }

        var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
        var (month, _) = MonthRange(ranges.Min(r => r.From < today ? r.From : today));
        for (; month <= today; month = month.AddMonths(1))
        {
            var next = month.AddMonths(1);
            if (ranges.Any(r => r.From <= today && r.From < next && (r.To == null || r.To > month)))
                await RequireOpenFinancialPeriodAsync(db, month, token);
        }
    }
}

public sealed class CatalogRateException(string message) : InvalidOperationException(message);
