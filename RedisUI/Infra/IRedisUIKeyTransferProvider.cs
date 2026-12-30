namespace RedisUI.Infra;

/// <summary>Optional atomic same-database operations. Never overwrite an existing destination.</summary>
public interface IRedisUIKeyTransferProvider
{
    Task<bool> TransferKeyAsync(int database, string source, string destination, bool rename,
        CancellationToken cancellationToken = default);
}
