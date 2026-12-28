using Bam.Data;
using Bam.Data.Dynamic.Objects;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Data.Repositories;
using Bam.Protocol.Profile;
using Bam.Data.Objects;
using Bam.Encryption;
using Bam.Storage;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests;

/// <summary>
/// A catalog shaped like Server1's: identity on whoiam.is (named-host), the platform on threeheadz.com (application),
/// logger on lumberjack.live and site-host (product-host), and twice, a named-host application broken on purpose with
/// two customer-host domains.
/// </summary>
internal sealed class FixedCatalogSource : ICatalogSource
{
    public CatalogDocument Load() => new CatalogDocument
    {
        Applications = new List<ApplicationEntry>
        {
            new ApplicationEntry { Handle = "identity", Name = "Identity", CustomerAddresses = CustomerAddressKinds.NamedHost },
            new ApplicationEntry { Handle = "digital-operations", Name = "Digital Operations", CustomerAddresses = CustomerAddressKinds.Application },
            new ApplicationEntry { Handle = "logger", Name = "Logger", CustomerAddresses = CustomerAddressKinds.ProductHost },
            new ApplicationEntry { Handle = "site-host", Name = "Site host" },
            new ApplicationEntry { Handle = "twice", Name = "On two domains", CustomerAddresses = CustomerAddressKinds.NamedHost },
        },
        Products = new List<ProductEntry>
        {
            new ProductEntry { Handle = "digital-operations-platform", Name = "Platform", Applications = new List<string> { "digital-operations" } },
            new ProductEntry { Handle = "whoiam", Name = "WhoIAm", Applications = new List<string> { "identity" } },
            new ProductEntry { Handle = "lumberjack", Name = "Lumberjack", Applications = new List<string> { "logger" } },
        },
        Skus = new List<SkuEntry>
        {
            new SkuEntry { Handle = "platform-essential", Name = "Essential", Product = "digital-operations-platform", Quantity = 1, Unit = "plan", Interval = SkuIntervals.Month },
            new SkuEntry { Handle = "whoiam-seat", Name = "Seat", Product = "whoiam", Quantity = 1, Unit = "seat", Interval = SkuIntervals.Month },
        },
        Bundles = new List<BundleEntry>
        {
            new BundleEntry { Handle = "essential", Name = "Essential", Skus = new List<string> { "platform-essential" } },
            new BundleEntry { Handle = "both", Name = "Both", Skus = new List<string> { "platform-essential", "whoiam-seat" } },
        },
        Domains = new List<DomainEntry>
        {
            new DomainEntry { Name = "threeheadz.com", Roles = new List<string> { DomainRoles.Organization, DomainRoles.Product }, MainRole = DomainRoles.Organization, Status = "live", Application = "digital-operations", Pages = new List<string> { "retail" } },
            new DomainEntry { Name = "whoiam.is", Roles = new List<string> { DomainRoles.Application, DomainRoles.Product }, MainRole = DomainRoles.Product, Status = "live", Application = "identity", CustomerHosts = true },
            new DomainEntry { Name = "lumberjack.live", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = "live", Product = "lumberjack", Application = "logger" },
            new DomainEntry { Name = "twice.one", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", Application = "twice", CustomerHosts = true },
            new DomainEntry { Name = "twice.two", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", Application = "twice", CustomerHosts = true },
        },
    };
}

/// <summary>A ledger in memory, for the engine's tests.</summary>
internal sealed class MemoryOnboardingLedger : IOnboardingLedger
{
    private readonly Dictionary<string, OnboardingStepRecord> _records = new Dictionary<string, OnboardingStepRecord>(StringComparer.Ordinal);
    private readonly Dictionary<string, OnboardingOrderRecord> _orders = new Dictionary<string, OnboardingOrderRecord>(StringComparer.Ordinal);

    public int Writes { get; private set; }

    public List<OnboardingUndoState> UndoStates { get; } = new List<OnboardingUndoState>();

    public void Record(OnboardingStepRecord record)
    {
        _records[record.OrderKey + "|" + record.Step] = record;
        Writes++;
    }

    public OnboardingStepRecord? Find(string orderKey, string step) =>
        _records.TryGetValue(orderKey + "|" + step, out OnboardingStepRecord? record) ? record : null;

    public IReadOnlyList<OnboardingStepRecord> Find(string orderKey) =>
        _records.Values.Where(record => record.OrderKey == orderKey).ToList();

    public void RecordOrder(OnboardingOrderRecord record)
    {
        _orders[record.OrderKey] = record;
        UndoStates.Add(record.UndoState);
        Writes++;
    }

    public OnboardingOrderRecord? FindOrder(string orderKey) =>
        _orders.TryGetValue(orderKey, out OnboardingOrderRecord? record) ? record : null;

    public void ClearSteps(string orderKey)
    {
        foreach (string key in _records.Keys.Where(key => key.StartsWith(orderKey + "|", StringComparison.Ordinal)).ToList())
        {
            _records.Remove(key);
        }
        Writes++;
    }
}

/// <summary>
/// A ledger that lets a set number of writes through and then dies, as a process that stops: the write that would be
/// next, and every one after, throws. The writes that got through stay in the inner ledger.
/// </summary>
internal sealed class DyingLedger : IOnboardingLedger
{
    private readonly IOnboardingLedger _inner;
    private int _writesLeft;

    /// <param name="inner">Where the writes that get through go.</param>
    /// <param name="writes">How many writes get through; negative never dies.</param>
    public DyingLedger(IOnboardingLedger inner, int writes)
    {
        _inner = inner;
        _writesLeft = writes;
    }

    /// <summary>How many writes were made or attempted.</summary>
    public int Attempts { get; private set; }

    public bool Died { get; private set; }

    public void Record(OnboardingStepRecord record)
    {
        Write();
        _inner.Record(record);
    }

    public OnboardingStepRecord? Find(string orderKey, string step) => _inner.Find(orderKey, step);

    public IReadOnlyList<OnboardingStepRecord> Find(string orderKey) => _inner.Find(orderKey);

    public void RecordOrder(OnboardingOrderRecord record)
    {
        Write();
        _inner.RecordOrder(record);
    }

    public OnboardingOrderRecord? FindOrder(string orderKey) => _inner.FindOrder(orderKey);

    public void ClearSteps(string orderKey)
    {
        Write();
        _inner.ClearSteps(orderKey);
    }

    private void Write()
    {
        Attempts++;
        if (Died || _writesLeft == 0)
        {
            Died = true;
            throw new ProcessStoppedException();
        }
        _writesLeft--;
    }
}

/// <summary>The process stopped: nothing after it ran.</summary>
internal sealed class ProcessStoppedException : Exception
{
    public ProcessStoppedException() : base("The process stopped.")
    {
    }
}

/// <summary>
/// Whether an organization holds people, as a stand-in for bam.protocol's occupancy check: every tenant reads empty
/// until told otherwise. Counts its reads.
/// </summary>
internal sealed class MemoryTenantOccupancy : ITenantOccupancy
{
    private readonly Dictionary<string, TenantOccupancyResult> _results = new Dictionary<string, TenantOccupancyResult>(StringComparer.Ordinal);

    /// <summary>What every tenant not set reads as.</summary>
    public TenantOccupancyResult Default { get; set; } = new TenantOccupancyResult.Empty();

    public int Reads { get; private set; }

    /// <summary>Every tenant id read, in order.</summary>
    public List<string> ReadIds { get; } = new List<string>();

    public void Set(string tenantId, TenantOccupancyResult result) => _results[tenantId] = result;

    public Task<TenantOccupancyResult> ReadAsync(string tenantId, CancellationToken cancellationToken = default)
    {
        Reads++;
        ReadIds.Add(tenantId);
        // As the contract says: a malformed id can't be read, and a well-formed one nobody set reads as Default (Empty).
        if (!TenantIds.IsValid(tenantId))
        {
            return Task.FromResult<TenantOccupancyResult>(new TenantOccupancyResult.Unreadable());
        }
        return Task.FromResult(_results.TryGetValue(tenantId, out TenantOccupancyResult? result) ? result : Default);
    }
}

/// <summary>A live check that answers what it's told, or throws, and counts its calls.</summary>
internal sealed class FixedLiveCheck : ILiveCheck
{
    private readonly Queue<LiveAnswer?> _answers;

    /// <param name="source">The source's name.</param>
    /// <param name="answers">Answers in turn; the last repeats. Null means throw (didn't answer).</param>
    public FixedLiveCheck(string source, params LiveAnswer?[] answers)
    {
        Source = source;
        _answers = new Queue<LiveAnswer?>(answers);
    }

    public string Source { get; }

    public int Calls { get; private set; }

    public LiveCheckSubject? LastSubject { get; private set; }

    public LiveAnswer Check(LiveCheckSubject subject)
    {
        Calls++;
        LastSubject = subject;
        LiveAnswer? answer = _answers.Count > 1 ? _answers.Dequeue() : _answers.Peek();
        return answer ?? throw new TimeoutException(Source + " timed out");
    }
}

/// <summary>A step that records what it's asked to do, and can be told to refuse or to fail once.</summary>
internal sealed class RecordingStep : IOnboardingStep
{
    private readonly List<string> _calls;

    public RecordingStep(string name, List<string> calls)
    {
        Name = name;
        _calls = calls;
    }

    public string Name { get; }

    public bool Refuse { get; set; }

    public int FailTimes { get; set; }

    public bool FailWithPartial { get; set; }

    public int Applies { get; private set; }

    public bool? LastResuming { get; private set; }

    public IReadOnlyList<string>? LastUndone { get; private set; }

    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        _calls.Add("preview " + Name);
        if (Refuse)
        {
            throw new OnboardingRefusedException(Name + " refuses");
        }
        return new[] { "change " + Name };
    }

    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming)
    {
        _calls.Add("apply " + Name);
        Applies++;
        LastResuming = resuming;
        if (FailTimes > 0)
        {
            FailTimes--;
            if (FailWithPartial)
            {
                throw new OnboardingStepException(Name + " failed part-way", new[] { Name + ":partial" });
            }
            throw new InvalidOperationException(Name + " failed");
        }
        return new[] { Name + ":made" };
    }

    public string? RefuseUndo { get; set; }

    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        _calls.Add("can-undo " + Name);
        return RefuseUndo;
    }

    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        _calls.Add("undo " + Name);
        LastUndone = created;
    }
}

internal static class OnboardingStores
{
    /// <summary>The order every step test starts from: Contoso, listed, on identity at dev.</summary>
    public static readonly OnboardingOrder Contoso = new OnboardingOrder { Listing = OnboardingListing.Listed, ListingReference = "email 2026-12-20", OrganizationHandle = "contoso", Name = "Contoso", Applications = new[] { "identity" } };

    /// <summary>The real steps over one store, the name-claims double, and a profile manager.</summary>
    public static OnboardingRun Run(IProfileManager profiles, IRepository store, MemoryNameClaims claims, params ILiveCheck[] liveChecks) =>
        Run(profiles, store, claims, OnboardingLiveSources.None, liveChecks);

    /// <summary>The real steps over one store, the name-claims double, a profile manager and the level's live sources.</summary>
    public static OnboardingRun Run(IProfileManager profiles, IRepository store, MemoryNameClaims claims, OnboardingLiveSources sources, params ILiveCheck[] liveChecks) =>
        Run(profiles, store, claims, new MemoryTenantOccupancy(), new RepositoryOnboardingLedger(store), sources, liveChecks);

    /// <summary>The real steps over one store, with the given occupancy check.</summary>
    public static OnboardingRun Run(IProfileManager profiles, IRepository store, MemoryNameClaims claims, ITenantOccupancy occupancy) =>
        Run(profiles, store, claims, occupancy, new RepositoryOnboardingLedger(store), OnboardingLiveSources.None);

    /// <summary>The real steps over one store, with the given occupancy check and ledger.</summary>
    public static OnboardingRun Run(IProfileManager profiles, IRepository store, MemoryNameClaims claims, ITenantOccupancy occupancy, IOnboardingLedger ledger, OnboardingLiveSources sources, params ILiveCheck[] liveChecks)
    {
        FixedCatalogSource catalog = new FixedCatalogSource();
        CatalogRules rules = new CatalogRules();
        RepositoryListingAnswers answers = new RepositoryListingAnswers(store);
        return new OnboardingRun(
            new IOnboardingStep[]
            {
                new OrganizationStep(profiles, catalog, rules, claims, answers, occupancy),
                new BrandStep(catalog, rules, claims, store),
                new HostStep(catalog, new RepositoryHostStore(store, answers), new HostNames(), claims, answers, new RepositoryDomainProofs(store)),
            },
            ledger,
            liveChecks,
            sources);
    }

    /// <summary>A file-backed, encrypted object store under ./.bam/tests/&lt;name&gt;, emptied first.</summary>
    public static ObjectDataRepository Create(string testName)
    {
        string rootPath = $"./.bam/tests/{testName}";
        if (Directory.Exists(rootPath))
        {
            Directory.Delete(rootPath, true);
        }
        AesKey aesKey = new AesKey();
        ICompositeKeyCalculator compositeKeyCalculator = new CompositeKeyCalculator();
        IObjectDataIdentityCalculator identityCalculator = new ObjectDataIdentityCalculator();
        IObjectDataLocatorFactory locatorFactory = new ObjectDataLocatorFactory(identityCalculator);
        IObjectEncoderDecoder encoderDecoder = new JsonObjectDataEncoder();
        IObjectDataFactory factory = new ObjectDataFactory(locatorFactory, encoderDecoder);
        IRootStorageHolder rootStorage = new RootStorageHolder(rootPath);
        IObjectDataStorageManager storageManager = new EncryptedFsObjectDataStorageManager(rootStorage, factory, new AesEncryptor(aesKey), new AesDecryptor(aesKey));
        IObjectDataWriter writer = new ObjectDataWriter(factory, storageManager);
        IObjectDataReader reader = new ObjectDataReader(storageManager);
        IObjectDataIndexer indexer = new ObjectDataIndexer(storageManager, compositeKeyCalculator);
        IObjectDataSearchIndexer searchIndexer = new ObjectDataSearchIndexer(storageManager, indexer);
        IObjectDataSearcher searcher = new ObjectDataSearcher(searchIndexer, reader, indexer);
        IObjectDataDeleter deleter = new ObjectDataDeleter(factory, storageManager, compositeKeyCalculator);
        IObjectDataArchiver archiver = new ObjectDataArchiver(factory, storageManager, compositeKeyCalculator);
        return new ObjectDataRepository(factory, writer, indexer, deleter, archiver, reader, searcher, searchIndexer, compositeKeyCalculator);
    }

    /// <summary>A SQLite store under a new temporary directory, with onboarding's types added and their tables made.</summary>
    public static DaoRepository Sqlite(string name) => Sqlite(Path.Combine(Path.GetTempPath(), "bam-onboarding-" + name + "-" + Guid.NewGuid().ToString("N")), "Onboarding");

    /// <summary>A SQLite store in <paramref name="directory"/>, with onboarding's types added and their tables made.</summary>
    public static DaoRepository Sqlite(string directory, string database)
    {
        Directory.CreateDirectory(directory);
        ServiceRegistry generators = new ServiceRegistry()
            .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
            .For<ISchemaProvider>().Use<SchemaProvider>()
            .For<IDaoGenerator>().Use<DaoGenerator>()
            .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
        DaoRepository repository = new DaoRepository(generators.Get<ISchemaProvider>(), generators.Get<IDaoGenerator>(), generators.Get<IWrapperGenerator>(), new SQLiteDatabase(directory, database), null);
        repository.WarningsAsErrors = false;
        foreach (Type type in OnboardingStoreCheck.StoredTypes)
        {
            repository.AddType(type);
        }
        foreach (Type type in OnboardingStoreCheck.StoredTypes)
        {
            repository.RetrieveAll(type).Cast<object>().ToList();
        }
        return repository;
    }

    /// <summary>Makes the SQLite database refuse every <paramref name="operation"/> (INSERT, UPDATE or DELETE) on <paramref name="type"/>'s table, as a store that refuses a write.</summary>
    public static void Refuse(DaoRepository repository, Type type, string operation) =>
        repository.Database.ExecuteSql($"CREATE TRIGGER refuse_{type.Name}_{operation} BEFORE {operation} ON {type.Name} BEGIN SELECT RAISE(ABORT, 'refused by the test'); END;", Array.Empty<System.Data.Common.DbParameter>());

    public static string Catch(Action action)
    {
        try
        {
            action();
            return "no exception";
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }
}
