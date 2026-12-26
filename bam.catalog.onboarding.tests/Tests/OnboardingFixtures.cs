using Bam.Data.Dynamic.Objects;
using Bam.Data.Objects;
using Bam.Encryption;
using Bam.Storage;

namespace Bam.Catalog.Onboarding.Tests;

/// <summary>A catalog shaped like Server1's: identity on whoiam.is, the platform on threeheadz.com.</summary>
internal sealed class FixedCatalogSource : ICatalogSource
{
    public CatalogDocument Load() => new CatalogDocument
    {
        Applications = new List<ApplicationEntry>
        {
            new ApplicationEntry { Handle = "identity", Name = "Identity" },
            new ApplicationEntry { Handle = "digital-operations", Name = "Digital Operations" },
            new ApplicationEntry { Handle = "logger", Name = "Logger" },
            new ApplicationEntry { Handle = "twice", Name = "On two domains" },
        },
        Products = new List<ProductEntry>
        {
            new ProductEntry { Handle = "digital-operations-platform", Name = "Platform", Applications = new List<string> { "digital-operations" } },
            new ProductEntry { Handle = "whoiam", Name = "WhoIAm", Applications = new List<string> { "identity" } },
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
            new DomainEntry { Name = "twice.one", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", Application = "twice", CustomerHosts = true },
            new DomainEntry { Name = "twice.two", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", Application = "twice", CustomerHosts = true },
        },
    };
}

/// <summary>A ledger in memory, for the engine's tests.</summary>
internal sealed class MemoryOnboardingLedger : IOnboardingLedger
{
    private readonly Dictionary<string, OnboardingStepRecord> _records = new Dictionary<string, OnboardingStepRecord>(StringComparer.Ordinal);

    public int Writes { get; private set; }

    public void Record(OnboardingStepRecord record)
    {
        _records[record.OrderKey + "|" + record.Step] = record;
        Writes++;
    }

    public OnboardingStepRecord? Find(string orderKey, string step) =>
        _records.TryGetValue(orderKey + "|" + step, out OnboardingStepRecord? record) ? record : null;

    public IReadOnlyList<OnboardingStepRecord> Find(string orderKey) =>
        _records.Values.Where(record => record.OrderKey == orderKey).ToList();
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
