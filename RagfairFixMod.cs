using RagfairFix.Patches;
using RagfairFix.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;

namespace RagfairFix;

[Injectable(TypePriority = OnLoadOrder.SaveCallbacks + 1)]
public class RagfairFixMod(ISptLogger<RagfairFixMod> logger, SaveServer saveServer) : IOnLoad
{
    public async Task OnLoad()
    {
        new ReturnUnsoldPlayerOfferQuantityPatch().Enable();
        new ReturnUnsoldPlayerOfferOwnerPatch(saveServer, logger).Enable();

        var cleanupService = new StartupOrphanOfferCleanupService(saveServer, logger);
        await cleanupService.RepairOrphanedOfferOwnersAsync();

        logger.Info("Ragfair fix loaded");
    }
}
