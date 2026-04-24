using System;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Data;
using CloudLocal.Core.Models;
using CloudLocal.Core.Services;

namespace CloudLocal.Services;

/// <summary>
/// Central service container — bootstraps and holds references to all backend services.
/// </summary>
public class AppServices : IDisposable
{
    public AppDbContext Db { get; }
    public DeviceInfo LocalDevice { get; }
    public DiscoveryService Discovery { get; }
    public FileIndexer Indexer { get; }
    public TransferServer Server { get; }
    public TransferClient Client { get; }

    public AppServices()
    {
        // Database
        Db = new AppDbContext();
        Db.Database.EnsureCreated();

        // Local device info
        var ips = DiscoveryService.GetLocalIpAddresses();
        LocalDevice = new DeviceInfo
        {
            IpAddress = ips.Count > 0 ? ips[0] : "127.0.0.1",
        };

        // Services
        Indexer = new FileIndexer(Db);
        Discovery = new DiscoveryService(LocalDevice);
        Server = new TransferServer(LocalDevice.Port, Db, Indexer);
        Client = new TransferClient(Db);
    }

    /// <summary>
    /// Starts all background services (discovery broadcasting, transfer server).
    /// </summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        Discovery.Start();
        await Server.StartAsync(ct);
    }

    /// <summary>
    /// Stops all background services gracefully.
    /// </summary>
    public async Task StopAsync()
    {
        Discovery.Stop();
        await Server.StopAsync();
    }

    public void Dispose()
    {
        Client.Dispose();
        Discovery.Dispose();
        Server.Dispose();
        Db.Dispose();
        GC.SuppressFinalize(this);
    }
}
