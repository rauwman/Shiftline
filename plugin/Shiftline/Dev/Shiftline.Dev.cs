#if DEBUG
namespace Shiftline.Plugin
{
    /// <summary>Developer tools (Debug builds only): runs a job from PluginsData\Shiftline\dev-request.txt after the start (see DevInbox).</summary>
    public partial class Shiftline
    {
        partial void StartDevTools()
        {
            DevInbox.Start(this);
        }
    }
}
#endif
