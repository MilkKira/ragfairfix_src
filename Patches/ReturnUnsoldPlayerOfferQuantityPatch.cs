using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Services;

namespace RagfairFix.Patches;

public class ReturnUnsoldPlayerOfferQuantityPatch : AbstractPatch
{
    public ReturnUnsoldPlayerOfferQuantityPatch()
        : base("com.ch46284.ragfair-fix.return-unsold-quantity")
    {
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(RagfairOfferService),
            "ReturnUnsoldPlayerOffer",
            [typeof(RagfairOffer)]);
    }

    [PatchPrefix]
    private static void Prefix(RagfairOffer playerOffer)
    {
        if (playerOffer.Items is not { Count: > 0 } items || playerOffer.Quantity < 1)
        {
            return;
        }

        var rootItem = items[0];
        var upd = rootItem.Upd ?? new Upd();
        rootItem.Upd = upd;
        upd.StackObjectsCount = playerOffer.Quantity;
        upd.OriginalStackObjectsCount = null;
    }
}
