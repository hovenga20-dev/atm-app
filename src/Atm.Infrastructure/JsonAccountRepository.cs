using System.Text.Json;
using System.Text.Json.Serialization;
using Atm.Application;
using Atm.Domain;

namespace Atm.Infrastructure;

/// <summary>
/// Stores all accounts and their history in one JSON file.
/// Every operation takes a lock, loads the file, runs, and saves only on success,
/// so operations never interleave and a failure never leaves partial changes.
/// </summary>
public class JsonAccountRepository(string filePath) : IAccountRepository
{
    private const decimal SeedBalance = 1000m;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<IReadOnlyList<Account>> GetAllAsync()
    {
        await _lock.WaitAsync();
        try
        {
            return await LoadAsync();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<T> ExecuteAsync<T>(Func<IList<Account>, T> operation)
    {
        await _lock.WaitAsync();
        try
        {
            var accounts = await LoadAsync();
            var result = operation(accounts); // if this throws, nothing is saved
            await SaveAsync(accounts);
            return result;
        }
        finally
        {
            _lock.Release();
        }
    }

    // Caller must hold the lock. A missing file is seeded and saved immediately,
    // so the generated account ids stay the same on every later read.
    private async Task<List<Account>> LoadAsync()
    {
        if (!File.Exists(filePath))
        {
            var seeded = new List<Account>
            {
                new(Guid.NewGuid(), "Checking", SeedBalance),
                new(Guid.NewGuid(), "Savings", SeedBalance)
            };
            await SaveAsync(seeded);
            return seeded;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<Account>>(stream, JsonOptions)
               ?? throw new InvalidOperationException($"'{filePath}' is empty or invalid.");
    }

    // Write to a temp file, then swap it in: a crash mid-write cannot corrupt the real file.
    private async Task SaveAsync(List<Account> accounts)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        Directory.CreateDirectory(directory);

        var tempPath = filePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, accounts, JsonOptions);
        }
        File.Move(tempPath, filePath, overwrite: true);
    }
}
