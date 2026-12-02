using ParkGate.Application.Common;
using ParkGate.Application.Security;
using ParkGate.Application.Settings.Models;
using ParkGate.Application.Settings.Services;
using ParkGate.Application.Settings.Validators;
using ParkGate.Application.Ports.Persistence;
using ParkGate.Application.Ports.Security;
using ParkGate.Application.Ports.Settings;
using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;
using ParkGate.Domain.ValueObjects;

namespace ParkGate.Application.Tests.Common;

public sealed class FakePasswordHasher : IPasswordHasher
{
    public string HashPassword(string password) => $"HASHED_{password}";

    public bool VerifyPassword(string password, string passwordHash, out bool needsRehash)
    {
        needsRehash = false;
        return passwordHash == $"HASHED_{password}";
    }
}

public sealed class FakeUserRepository : IUserRepository
{
    private readonly List<User> _users;
    private int _nextId = 1;

    public FakeUserRepository(List<User> users)
    {
        _users = users;
        _nextId = users.Count > 0 ? users.Max(u => u.Id) + 1 : 1;
    }

    public Task<User?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_users.FirstOrDefault(u => u.Id == id));
    }

    public Task<User?> GetByUserNameAsync(string userName, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_users.FirstOrDefault(u => u.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_users.Count);
    }

    public Task<IReadOnlyList<User>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<User>>(_users);

    public void Add(User user)
    {
        if (user.Id == 0)
        {
            typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _nextId++);
        }
        _users.Add(user);
    }

    public void Update(User user) { }
}

public sealed class FakeWorkstationRepository : IWorkstationRepository
{
    private readonly List<Workstation> _workstations;
    private int _nextId = 1;

    public FakeWorkstationRepository(List<Workstation> workstations)
    {
        _workstations = workstations;
        _nextId = workstations.Count > 0 ? workstations.Max(w => w.Id) + 1 : 1;
    }

    public Task<Workstation?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_workstations.FirstOrDefault(w => w.Id == id));
    }

    public Task<Workstation?> GetByMachineNameAsync(string machineName, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_workstations.FirstOrDefault(w => w.MachineName.Equals(machineName, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<IReadOnlyList<Workstation>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Workstation>>(_workstations);

    public void Add(Workstation workstation)
    {
        if (workstation.Id == 0)
        {
            typeof(Workstation).GetProperty(nameof(Workstation.Id))!.SetValue(workstation, _nextId++);
        }
        _workstations.Add(workstation);
    }

    public void Update(Workstation workstation) { }
}

public sealed class FakeAppSettingRepository : IAppSettingRepository, IAppSettingsStore
{
    private readonly Dictionary<string, AppSetting> _settings = new(StringComparer.OrdinalIgnoreCase);

    public Task<AppSetting?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        _settings.TryGetValue(key, out var setting);
        return Task.FromResult(setting);
    }

    public Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, string> dict = _settings.ToDictionary(k => k.Key, v => v.Value.Value);
        return Task.FromResult(dict);
    }

    public Task<string?> GetValueAsync(string key, CancellationToken cancellationToken = default)
    {
        _settings.TryGetValue(key, out var setting);
        return Task.FromResult(setting?.Value);
    }

    public Task SetValueAsync(string key, string value, int? updatedByUserId = null, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        if (_settings.TryGetValue(key, out var existing))
        {
            existing.Update(value, now, updatedByUserId);
        }
        else
        {
            _settings[key] = new AppSetting(key, value, now, updatedByUserId);
        }

        return Task.CompletedTask;
    }

    public void Add(AppSetting setting) => _settings[setting.Key] = setting;

    public void Update(AppSetting setting) => _settings[setting.Key] = setting;
}

public sealed class FakeOrganizationRepository : IOrganizationRepository
{
    private readonly List<Organization> _organizations;
    private int _nextId = 1;

    public FakeOrganizationRepository(List<Organization> organizations)
    {
        _organizations = organizations;
        _nextId = organizations.Count > 0 ? organizations.Max(o => o.Id) + 1 : 1;
    }

    public Task<Organization?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_organizations.FirstOrDefault(o => o.Id == id));

    public Task<Organization?> GetByCodeAsync(string code, CancellationToken cancellationToken = default) =>
        Task.FromResult(_organizations.FirstOrDefault(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase)));

    public Task<Organization?> GetByNameAsync(string nameAr, CancellationToken cancellationToken = default) =>
        Task.FromResult(_organizations.FirstOrDefault(o => o.NameAr.Equals(nameAr, StringComparison.OrdinalIgnoreCase)));

    public Task<Organization?> GetDefaultAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_organizations.FirstOrDefault(o => o.IsDefault));

    public Task<IReadOnlyList<Organization>> GetAllAsync(bool activeOnly = false, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Organization>>(activeOnly ? _organizations.Where(o => o.IsActive).ToList() : _organizations);

    public void Add(Organization organization)
    {
        if (organization.Id == 0)
        {
            typeof(Organization).GetProperty(nameof(Organization.Id))!.SetValue(organization, _nextId++);
        }
        _organizations.Add(organization);
    }

    public void Update(Organization organization) { }
}

public sealed class FakeBeneficiaryRepository : IBeneficiaryRepository
{
    private readonly List<Beneficiary> _beneficiaries;
    private readonly List<EntryAttempt> _attempts;

    public FakeBeneficiaryRepository(List<Beneficiary> beneficiaries, List<EntryAttempt> attempts)
    {
        _beneficiaries = beneficiaries;
        _attempts = attempts;
    }

    public Task<Beneficiary?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_beneficiaries.FirstOrDefault(b => b.Id == id));

    public Task<IReadOnlyList<string>> GetCardNumbersByOrganizationAsync(int organizationId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(_beneficiaries.Where(b => b.OrganizationId == organizationId).Select(b => b.CardNumber.Value).ToList());

    public Task<IReadOnlyList<Beneficiary>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var idSet = ids.ToHashSet();
        IReadOnlyList<Beneficiary> matches = _beneficiaries.Where(b => idSet.Contains(b.Id)).ToList();
        return Task.FromResult(matches);
    }

    public Task<Beneficiary?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_beneficiaries.FirstOrDefault(b => b.Id == id));

    public Task<IReadOnlyList<Beneficiary>> GetByCardNumberAsync(CardNumber cardNumber, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Beneficiary> matches = _beneficiaries.Where(b => b.CardNumber == cardNumber).ToList();
        return Task.FromResult(matches);
    }

    public Task<Beneficiary?> GetByOrgAndCardAsync(int organizationId, CardNumber cardNumber, CancellationToken cancellationToken = default) =>
        Task.FromResult(_beneficiaries.FirstOrDefault(b => b.OrganizationId == organizationId && b.CardNumber == cardNumber));

    public Task<bool> ExistsNationalIdAsync(NationalId nationalId, Guid? excludeId = null, CancellationToken cancellationToken = default)
    {
        var exists = _beneficiaries.Any(b => b.NationalId == nationalId && (!excludeId.HasValue || b.Id != excludeId.Value));
        return Task.FromResult(exists);
    }

    public Task<DateTime?> GetLatestGrantedEntryUtcAsync(Guid beneficiaryId, CancellationToken cancellationToken = default)
    {
        var latest = _attempts
            .Where(a => a.BeneficiaryId == beneficiaryId && !a.IsVoided && (a.Result == EntryResult.Allowed || a.Result == EntryResult.Overridden))
            .OrderByDescending(a => a.AttemptedAtUtc)
            .FirstOrDefault();

        return Task.FromResult(latest?.AttemptedAtUtc);
    }

    public Task<IReadOnlyList<Beneficiary>> SearchAsync(string searchTerm, int maxResults = 50, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            IReadOnlyList<Beneficiary> all = _beneficiaries.OrderBy(b => b.FullName).Take(maxResults).ToList();
            return Task.FromResult(all);
        }

        var trimmed = searchTerm.Trim();
        var hasCard = CardNumber.TryCreate(trimmed, out var card);
        var hasPhone = PhoneNumber.TryCreate(trimmed, out var phone);
        var hasNatId = NationalId.TryCreate(trimmed, out var natId);

        IReadOnlyList<Beneficiary> matches = _beneficiaries
            .Where(b => b.FullName.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                        (hasCard && b.CardNumber == card) ||
                        (hasPhone && b.Phone == phone) ||
                        (hasNatId && b.NationalId == natId))
            .Take(maxResults)
            .ToList();

        return Task.FromResult(matches);
    }

    public void Add(Beneficiary beneficiary) => _beneficiaries.Add(beneficiary);

    public void Update(Beneficiary beneficiary) { }
}

public sealed class FakeEntryAttemptRepository : IEntryAttemptRepository
{
    private readonly List<EntryAttempt> _attempts;

    public FakeEntryAttemptRepository(List<EntryAttempt> attempts)
    {
        _attempts = attempts;
    }

    public Task<EntryAttempt?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_attempts.FirstOrDefault(a => a.Id == id));

    public Task<EntryAttempt?> GetLatestAttemptForBeneficiaryAsync(Guid beneficiaryId, CancellationToken cancellationToken = default)
    {
        var latest = _attempts
            .Where(a => a.BeneficiaryId == beneficiaryId)
            .OrderByDescending(a => a.AttemptedAtUtc)
            .FirstOrDefault();
        return Task.FromResult(latest);
    }

    public Task<EntryAttempt?> GetLatestDenialAsync(Guid beneficiaryId, int workstationId, CancellationToken cancellationToken = default)
    {
        var latest = _attempts
            .Where(a => a.BeneficiaryId == beneficiaryId && a.WorkstationId == workstationId && a.Result == EntryResult.Denied)
            .OrderByDescending(a => a.AttemptedAtUtc)
            .FirstOrDefault();
        return Task.FromResult(latest);
    }

    public Task<IReadOnlyList<EntryAttempt>> GetHistoryByBeneficiaryIdAsync(Guid beneficiaryId, int maxResults = 100, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<EntryAttempt> list = _attempts
            .Where(a => a.BeneficiaryId == beneficiaryId)
            .OrderByDescending(a => a.AttemptedAtUtc)
            .Take(maxResults)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<EntryAttempt>> GetTodayByWorkstationIdAsync(int workstationId, DateOnly businessDate, int maxResults = 20, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<EntryAttempt> list = _attempts
            .Where(a => a.WorkstationId == workstationId && a.BusinessDate == businessDate)
            .OrderByDescending(a => a.AttemptedAtUtc)
            .Take(maxResults)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<bool> HasGrantedEntryOnAsync(Guid beneficiaryId, DateOnly businessDate, CancellationToken cancellationToken = default) =>
        Task.FromResult(_attempts.Any(a => a.BeneficiaryId == beneficiaryId && a.BusinessDate == businessDate && !a.IsVoided &&
                                           (a.Result == EntryResult.Allowed || a.Result == EntryResult.Overridden)));

    public Task<int> CountGrantedEntriesOnAsync(Guid beneficiaryId, DateOnly businessDate, CancellationToken cancellationToken = default) =>
        Task.FromResult(_attempts.Count(a => a.BeneficiaryId == beneficiaryId && a.BusinessDate == businessDate && !a.IsVoided &&
                                             (a.Result == EntryResult.Allowed || a.Result == EntryResult.Overridden)));

    public Task<TodayAttemptTotals> GetTodayTotalsAsync(int workstationId, DateOnly businessDate, CancellationToken cancellationToken = default)
    {
        var day = _attempts.Where(a => a.WorkstationId == workstationId && a.BusinessDate == businessDate).ToList();
        var entered = day.Where(a => !a.IsVoided && (a.Result == EntryResult.Allowed || a.Result == EntryResult.Overridden)).ToList();

        return Task.FromResult(new TodayAttemptTotals(
            Granted: entered.Count(a => a.Result == EntryResult.Allowed),
            Overridden: entered.Count(a => a.Result == EntryResult.Overridden),
            Denied: day.Count(a => a.Result == EntryResult.Denied),
            Persons: entered.Sum(a => a.TotalPersons),
            CompanionsByCategory: entered
                .SelectMany(a => a.Companions)
                .GroupBy(c => c.AgeCategoryId)
                .ToDictionary(g => g.Key, g => g.Sum(c => c.Count))));
    }

    public void Add(EntryAttempt attempt)
    {
        // The database numbers receipts (identity, T10.1); the fake does the same so the use case can read the number back.
        if (attempt.ReceiptNo == 0)
        {
            typeof(EntryAttempt).GetProperty(nameof(EntryAttempt.ReceiptNo))!.SetValue(attempt, _attempts.Count == 0 ? 1 : _attempts.Max(a => a.ReceiptNo) + 1);
        }

        _attempts.Add(attempt);
    }

    public void Update(EntryAttempt attempt) { }
}

public sealed class FakeAgeCategoryRepository : IAgeCategoryRepository
{
    private readonly List<AgeCategory> _categories;
    private int _nextId = 1;

    public FakeAgeCategoryRepository(List<AgeCategory> categories)
    {
        _categories = categories;
        _nextId = categories.Count > 0 ? categories.Max(c => c.Id) + 1 : 1;
    }

    public Task<AgeCategory?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_categories.FirstOrDefault(c => c.Id == id));

    public Task<IReadOnlyList<AgeCategory>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AgeCategory>>(_categories.Where(c => c.IsActive).OrderBy(c => c.SortOrder).ToList());

    public Task<IReadOnlyList<AgeCategory>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AgeCategory>>(_categories.OrderBy(c => c.SortOrder).ToList());

    public Task<AgeCategory?> GetByNameAsync(string nameAr, CancellationToken cancellationToken = default) =>
        Task.FromResult(_categories.FirstOrDefault(c => c.NameAr.Equals(nameAr, StringComparison.OrdinalIgnoreCase)));

    public void Add(AgeCategory category)
    {
        if (category.Id == 0)
        {
            typeof(AgeCategory).GetProperty(nameof(AgeCategory.Id))!.SetValue(category, _nextId++);
        }
        _categories.Add(category);
    }

    public void Update(AgeCategory category) { }
}

public sealed class FakeCityRepository : ICityRepository
{
    private readonly List<City> _cities = [];

    public IReadOnlyList<City> Cities => _cities;

    /// <summary>Adds a city with the next id, the way the database seed gives them.</summary>
    public City Add(string nameAr, int sortOrder, bool isActive = true)
    {
        var city = new City(nameAr, sortOrder, isActive);
        typeof(City).GetProperty(nameof(City.Id))!.SetValue(city, _cities.Count + 1);
        _cities.Add(city);
        return city;
    }

    public Task<IReadOnlyList<City>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<City>>(_cities.Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList());

    public Task<IReadOnlyList<City>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<City>>(_cities.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList());

    public Task<City?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_cities.FirstOrDefault(c => c.Id == id));
}

public sealed class FakeGiftVoucherRepository : IGiftVoucherRepository
{
    private readonly List<GiftVoucher> _vouchers = [];
    private int _nextId = 1;

    public IReadOnlyList<GiftVoucher> Vouchers => _vouchers.AsReadOnly();

    public Task<GiftVoucher?> GetByIdAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(_vouchers.FirstOrDefault(v => v.Id == id));

    public Task<GiftVoucher?> GetByTokenForUpdateAsync(Guid token, CancellationToken ct = default) =>
        Task.FromResult(_vouchers.FirstOrDefault(v => v.Token == token));

    public Task<DateTime?> GetLatestIssuedUtcAsync(Guid beneficiaryId, CancellationToken ct = default)
    {
        var latest = _vouchers
            .Where(v => v.BeneficiaryId == beneficiaryId && v.Status != Domain.Enums.GiftVoucherStatus.Voided)
            .OrderByDescending(v => v.IssuedAtUtc)
            .FirstOrDefault();
        return Task.FromResult(latest?.IssuedAtUtc);
    }

    public Task<IReadOnlyList<GiftVoucher>> GetNotVoidedForUpdateOnAsync(Guid beneficiaryId, DateOnly businessDate, CancellationToken ct = default)
    {
        IReadOnlyList<GiftVoucher> result = _vouchers
            .Where(v => v.BeneficiaryId == beneficiaryId && v.BusinessDate == businessDate && v.Status != Domain.Enums.GiftVoucherStatus.Voided)
            .ToList();
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<GiftVoucher>> GetRecentByBeneficiaryAsync(Guid beneficiaryId, int maxResults = 20, CancellationToken ct = default)
    {
        IReadOnlyList<GiftVoucher> result = _vouchers
            .Where(v => v.BeneficiaryId == beneficiaryId)
            .OrderByDescending(v => v.IssuedAtUtc)
            .Take(maxResults)
            .ToList();
        return Task.FromResult(result);
    }

    public void Add(GiftVoucher voucher)
    {
        if (voucher.Id == 0)
        {
            typeof(GiftVoucher).GetProperty(nameof(GiftVoucher.Id))!.SetValue(voucher, _nextId++);
        }
        _vouchers.Add(voucher);
    }
}

public sealed class FakeAuditLogRepository : IAuditLogRepository
{
    private readonly List<AuditLog> _logs = [];

    public IReadOnlyList<AuditLog> Logs => _logs;

    public void Add(AuditLog log) => _logs.Add(log);

    public Task<IReadOnlyList<AuditLog>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AuditLog>>(_logs.OrderByDescending(l => l.AtUtc).Take(count).ToList());

    public Task<IReadOnlyList<AuditLog>> SearchAsync(DateTime fromUtc, DateTime toUtc, IReadOnlyCollection<string>? actions, string? detailsFragment, int maxRows, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AuditLog>>(_logs
            .Where(l => l.AtUtc >= fromUtc && l.AtUtc < toUtc)
            .Where(l => actions is null || actions.Contains(l.Action))
            .Where(l => detailsFragment is null || (l.DetailsJson?.Contains(detailsFragment, StringComparison.Ordinal) ?? false))
            .OrderByDescending(l => l.AtUtc)
            .Take(maxRows)
            .ToList());
}

public sealed class FakeSyncOutboxRepository : ISyncOutboxRepository
{
    private readonly List<SyncOutbox> _outboxes = [];

    public IReadOnlyList<SyncOutbox> Items => _outboxes.AsReadOnly();

    public Task<IReadOnlyList<SyncOutbox>> GetPendingBatchAsync(int batchSize, int maxRetries, CancellationToken cancellationToken = default)
    {
        var pending = _outboxes
            .Where(x => !x.IsProcessed && x.RetryCount < maxRetries)
            .OrderBy(x => x.CreatedAtUtc)
            .Take(batchSize)
            .ToList();
        return Task.FromResult<IReadOnlyList<SyncOutbox>>(pending);
    }

    public Task AddAsync(SyncOutbox outbox, CancellationToken cancellationToken = default)
    {
        _outboxes.Add(outbox);
        return Task.CompletedTask;
    }

    public Task AddRangeAsync(IEnumerable<SyncOutbox> outboxes, CancellationToken cancellationToken = default)
    {
        _outboxes.AddRange(outboxes);
        return Task.CompletedTask;
    }

    public Task DeleteRangeAsync(IEnumerable<SyncOutbox> outboxes, CancellationToken cancellationToken = default)
    {
        foreach (var item in outboxes.ToList())
        {
            _outboxes.Remove(item);
        }
        return Task.CompletedTask;
    }

    public Task<int> GetPendingCountAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_outboxes.Count(x => !x.IsProcessed));
    }

    public Task<(int Pending, int Failed)> GetPendingAndFailedCountsAsync(int maxRetries, CancellationToken cancellationToken = default)
    {
        var unprocessed = _outboxes.Where(x => !x.IsProcessed).ToList();
        return Task.FromResult((unprocessed.Count(x => x.RetryCount < maxRetries), unprocessed.Count(x => x.RetryCount >= maxRetries)));
    }
}

/// <summary>F8: in-memory patterns; ids are given on Add, as the database would on save.</summary>
public sealed class FakeCardPatternRepository : ICardPatternRepository
{
    private int _nextId = 1;

    public List<OrganizationCardPattern> Patterns { get; } = [];

    public Task<IReadOnlyList<OrganizationCardPattern>> GetByOrganizationAsync(int organizationId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OrganizationCardPattern>>(Patterns.Where(p => p.OrganizationId == organizationId).ToList());

    public Task<OrganizationCardPattern?> GetByIdAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(Patterns.FirstOrDefault(p => p.Id == id));

    public Task<IReadOnlyList<OrganizationCardPattern>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OrganizationCardPattern>>(Patterns.OrderByDescending(p => p.ProposedAtUtc).ToList());

    public void Add(OrganizationCardPattern pattern)
    {
        typeof(OrganizationCardPattern).GetProperty(nameof(OrganizationCardPattern.Id))!.SetValue(pattern, _nextId++);
        Patterns.Add(pattern);
    }
}

/// <summary>F8: in-memory alerts.</summary>
public sealed class FakeCardPatternAlertRepository : ICardPatternAlertRepository
{
    private long _nextId = 1;

    public List<CardPatternAlert> Alerts { get; } = [];

    public void Add(CardPatternAlert alert)
    {
        typeof(CardPatternAlert).GetProperty(nameof(CardPatternAlert.Id))!.SetValue(alert, _nextId++);
        Alerts.Add(alert);
    }

    public Task<CardPatternAlert?> GetByIdAsync(long id, CancellationToken ct = default) =>
        Task.FromResult(Alerts.FirstOrDefault(a => a.Id == id));

    public Task<IReadOnlyList<string>> GetOpenCardNumbersAsync(int organizationId, string shape, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Open(organizationId, shape).Select(a => a.CardNumber).ToList());

    public Task<IReadOnlyList<CardPatternAlert>> GetOpenForUpdateAsync(int organizationId, string shape, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CardPatternAlert>>(Open(organizationId, shape).ToList());

    public Task<IReadOnlyList<CardPatternAlert>> ListAsync(bool openOnly, int maxRows, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CardPatternAlert>>(Alerts
            .Where(a => !openOnly || a.Status == ParkGate.Domain.CardPatterns.CardPatternAlertStatus.Open)
            .OrderByDescending(a => a.CreatedAtUtc).ThenByDescending(a => a.Id).Take(maxRows).ToList());

    public Task<IReadOnlySet<Guid>> GetBeneficiariesWithOpenAlertsAsync(IReadOnlyCollection<Guid> beneficiaryIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(Alerts
            .Where(a => a.Status == ParkGate.Domain.CardPatterns.CardPatternAlertStatus.Open && beneficiaryIds.Contains(a.BeneficiaryId))
            .Select(a => a.BeneficiaryId).ToHashSet());

    private IEnumerable<CardPatternAlert> Open(int organizationId, string shape) =>
        Alerts.Where(a => a.OrganizationId == organizationId && a.Shape == shape && a.Status == ParkGate.Domain.CardPatterns.CardPatternAlertStatus.Open);
}

public sealed class FakeUnitOfWork : IUnitOfWork
{
    public IUserRepository Users { get; }
    public IWorkstationRepository Workstations { get; }
    public IAppSettingRepository AppSettings { get; }
    public IBeneficiaryRepository Beneficiaries { get; }
    public IOrganizationRepository Organizations { get; }
    public IEntryAttemptRepository EntryAttempts { get; }
    public IAgeCategoryRepository AgeCategories { get; }
    public ICityRepository Cities => CitiesFake;
    public FakeCityRepository CitiesFake { get; } = new();
    public IAuditLogRepository AuditLogs { get; }
    public ISyncOutboxRepository SyncOutboxes { get; }
    public IGiftVoucherRepository GiftVouchers { get; }
    public ICardPatternRepository CardPatterns => CardPatternsFake;
    public ICardPatternAlertRepository CardPatternAlerts => CardPatternAlertsFake;
    public FakeCardPatternRepository CardPatternsFake { get; } = new();
    public FakeCardPatternAlertRepository CardPatternAlertsFake { get; } = new();

    public DateTime CurrentDbTime { get; set; } = new(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc);
    public int SaveChangesCalls { get; private set; }

    public FakeUnitOfWork(
        List<User> users,
        List<Workstation> workstations,
        FakeAppSettingRepository appSettings,
        List<Organization> organizations,
        List<Beneficiary> beneficiaries,
        List<EntryAttempt> attempts,
        List<AgeCategory> categories,
        FakeGiftVoucherRepository? giftVouchers = null)
    {
        Users = new FakeUserRepository(users);
        Workstations = new FakeWorkstationRepository(workstations);
        AppSettings = appSettings;
        Organizations = new FakeOrganizationRepository(organizations);
        Beneficiaries = new FakeBeneficiaryRepository(beneficiaries, attempts);
        EntryAttempts = new FakeEntryAttemptRepository(attempts);
        AgeCategories = new FakeAgeCategoryRepository(categories);
        AuditLogs = new FakeAuditLogRepository();
        SyncOutboxes = new FakeSyncOutboxRepository();
        GiftVouchers = giftVouchers ?? new FakeGiftVoucherRepository();
    }

    /// <summary>Audit rows added through this unit of work.</summary>
    public IReadOnlyList<AuditLog> AuditLogRows => ((FakeAuditLogRepository)AuditLogs).Logs;

    /// <summary>Audit actions that were part of the unit of work when it committed (R3.5: same transaction).</summary>
    public List<string> AuditActionsAtCommit { get; } = [];

    public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        AuditActionsAtCommit.Clear();
        AuditActionsAtCommit.AddRange(AuditLogRows.Select(l => l.Action));
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Audit rows that the last <see cref="SaveChangesAsync"/> call persisted (R6.11: same unit of work).</summary>
    public List<AuditLog> AuditRowsAtLastSave { get; } = [];

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCalls++;
        AuditRowsAtLastSave.Clear();
        AuditRowsAtLastSave.AddRange(AuditLogRows);
        return Task.FromResult(1);
    }

    public Task<DateTime> GetDbUtcNowAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CurrentDbTime);

    public void Dispose() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class FakeUnitOfWorkFactory : IUnitOfWorkFactory
{
    private readonly List<User> _users;
    private readonly List<Workstation> _workstations;
    private readonly FakeAppSettingRepository _appSettings;
    private readonly List<Organization> _organizations;
    private readonly List<Beneficiary> _beneficiaries;
    private readonly List<EntryAttempt> _attempts;
    private readonly List<AgeCategory> _categories;
    private readonly FakeGiftVoucherRepository _giftVouchers;

    public FakeUnitOfWork CurrentUow { get; }

    public FakeUnitOfWorkFactory(
        List<User>? users = null,
        List<Workstation>? workstations = null,
        FakeAppSettingRepository? appSettings = null,
        List<Organization>? organizations = null,
        List<Beneficiary>? beneficiaries = null,
        List<EntryAttempt>? attempts = null,
        List<AgeCategory>? categories = null,
        FakeGiftVoucherRepository? giftVouchers = null)
    {
        _users = users ?? [];
        _workstations = workstations ?? [];
        _appSettings = appSettings ?? new FakeAppSettingRepository();
        _organizations = organizations ?? [];
        _beneficiaries = beneficiaries ?? [];
        _attempts = attempts ?? [];
        _categories = categories ?? [];
        _giftVouchers = giftVouchers ?? new FakeGiftVoucherRepository();

        CurrentUow = new FakeUnitOfWork(
            _users,
            _workstations,
            _appSettings,
            _organizations,
            _beneficiaries,
            _attempts,
            _categories,
            _giftVouchers);
    }

    public IUnitOfWork Create() => CurrentUow;
}

/// <summary>Settings fixed by the test, to prove a use case reads them from <see cref="ISettingsService"/> (R3.6).</summary>
public sealed class StubSettingsService : ISettingsService
{
    public AppSettingsModel Current { get; set; } = new(
        DefaultCooldownMinutes: 720,
        MaxGroupSize: 10,
        DenialDedupMinutes: 5,
        PrefillCompanionsFromLastVisit: true,
        DenialSoundEnabled: true,
        MaxFailedLogins: 5,
        LockoutMinutes: 15,
        AutoLockMinutes: 0,
        ParkName: "Test Park",
        TimeZoneId: "Libya Standard Time");

    public Task<AppSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

    public Task<Result> UpdateSettingsAsync(UpdateSettingsRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Success());

    public void InvalidateCache() { }
}

public sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

public static class TestSettings
{
    /// <summary>The real cached settings service over the fake store, so tests keep configuring values through it.</summary>
    public static ISettingsService Over(FakeAppSettingRepository store) =>
        new SettingsService(
            store,
            new FakeUnitOfWorkFactory(appSettings: store),
            new CurrentUserContext(new CurrentWorkstationContext("TEST")),
            new CurrentWorkstationContext("TEST"),
            new UpdateSettingsRequestValidator(), TestSessions.Confirmations);
}

/// <summary>User sessions on a workstation of a given type (ADR-034: the type filters the role's permissions).</summary>
public static class TestSessions
{
    /// <summary>One store for every test: tokens are random, so tests never see each other's (T11.7).</summary>
    public static readonly PasswordConfirmationStore Confirmations = new();

    /// <summary>A fresh password confirmation for the signed-in user on that workstation (ADR-034 rule 4).</summary>
    public static string Confirm(ICurrentUser user, ICurrentWorkstation workstation) =>
        Confirmations.Issue(user.UserId!.Value, workstation.WorkstationId);

    public static CurrentWorkstationContext Workstation(WorkstationType type, string machineName = "TEST")
    {
        var workstation = new CurrentWorkstationContext(machineName);
        workstation.SetWorkstation(1, machineName, machineName, type);
        return workstation;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CurrentUserContext, CurrentWorkstationContext> Desks = new();

    public static CurrentUserContext User(WorkstationType type)
    {
        var workstation = Workstation(type);
        var user = new CurrentUserContext(workstation);
        Desks.Add(user, workstation);
        return user;
    }

    /// <summary>Moves a session made by <see cref="User"/> to a workstation of another type.</summary>
    public static void MoveTo(this CurrentUserContext user, WorkstationType type)
    {
        if (!Desks.TryGetValue(user, out var workstation))
        {
            throw new InvalidOperationException("Create the session with TestSessions.User to move it.");
        }

        workstation.SetWorkstation(1, workstation.MachineName, workstation.MachineName, type);
    }

    public static CurrentUserContext OnEntryDesk() => User(WorkstationType.EntryDesk);

    public static CurrentUserContext OnOffice() => User(WorkstationType.Office);
}
