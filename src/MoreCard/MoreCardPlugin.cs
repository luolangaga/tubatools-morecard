using TubaWinUi3.PluginSdk;
using MoreCard.Ui;

namespace MoreCard;

public sealed class MoreCardPlugin : ITubaPlugin, IPluginStartup
{
    private WidgetPatcher? _patcher;

    public void Register(IPluginHost host)
    {
        // Deliberately no host.RegisterTool / RegisterOpen here: MoreCard adds no built-in
        // tools. The three widget entries are installed into ComputerPage's own add-widget
        // menu from StartupAsync via fullTrust, so 内置工具 and search stay untouched.
    }

    public ValueTask StartupAsync(IPluginStartupContext context, CancellationToken ct = default)
    {
        _patcher?.Dispose();
        _patcher = null;
        if (context.HostAccess is { } host)
        {
            try
            {
                var patcher = new WidgetPatcher(host, context.DataDirectory, context.PluginId);
                patcher.Start();
                _patcher = patcher;
            }
            catch
            {
                // The tool page remains fully usable if a host build has a different widget tree.
            }
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken ct = default)
    {
        _patcher?.Dispose();
        _patcher = null;
        return ValueTask.CompletedTask;
    }
}
