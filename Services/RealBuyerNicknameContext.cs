using System.Threading;

namespace RagfairFix.Services;

/// <summary>
///     Carries the real buyer nickname from the player-purchase entry point to
///     the much deeper offer-sold locale formatter. The message-depth guard
///     keeps the nickname override limited to the <c>{buyerNickname}</c>
///     placeholder and leaves every other random PMC-name request unchanged.
/// </summary>
internal static class RealBuyerNicknameContext
{
    private static readonly AsyncLocal<string?> BuyerNickname = new();
    private static readonly AsyncLocal<int> OfferSoldMessageDepth = new();

    /// <summary>
    ///     Stores a buyer nickname and returns the value from the enclosing scope.
    /// </summary>
    /// <param name="nickname">The buyer nickname for the current purchase.</param>
    /// <returns>The buyer nickname from the enclosing scope.</returns>
    public static string? PushBuyerNickname(string? nickname)
    {
        var previousNickname = BuyerNickname.Value;
        BuyerNickname.Value = string.IsNullOrWhiteSpace(nickname) ? null : nickname;
        return previousNickname;
    }

    /// <summary>
    ///     Restores the buyer nickname from the enclosing scope.
    /// </summary>
    /// <param name="previousNickname">The buyer nickname to restore.</param>
    public static void RestoreBuyerNickname(string? previousNickname)
    {
        BuyerNickname.Value = previousNickname;
    }

    /// <summary>
    ///     Enters an offer-sold message scope and returns its previous depth.
    /// </summary>
    /// <returns>The depth of the enclosing offer-sold message scope.</returns>
    public static int EnterOfferSoldMessage()
    {
        var previousDepth = OfferSoldMessageDepth.Value;
        OfferSoldMessageDepth.Value = previousDepth + 1;
        return previousDepth;
    }

    /// <summary>
    ///     Restores the offer-sold message scope to its previous depth.
    /// </summary>
    /// <param name="previousDepth">The offer-sold message depth to restore.</param>
    public static void RestoreOfferSoldMessageDepth(int previousDepth)
    {
        OfferSoldMessageDepth.Value = previousDepth;
    }

    /// <summary>
    ///     Gets the captured buyer nickname when an offer-sold message is being formatted.
    /// </summary>
    /// <param name="maxLength">The maximum nickname length accepted by the caller.</param>
    /// <param name="nickname">
    ///     When this method returns, contains the captured and length-limited nickname.
    ///     This parameter is treated as uninitialized.
    /// </param>
    /// <returns>
    ///     <see langword="true" /> if a real buyer nickname is available in the current
    ///     offer-sold message scope; otherwise, <see langword="false" />.
    /// </returns>
    public static bool TryGetBuyerNickname(int maxLength, out string nickname)
    {
        var currentNickname = BuyerNickname.Value;
        if (OfferSoldMessageDepth.Value < 1 || string.IsNullOrWhiteSpace(currentNickname) || maxLength < 1)
        {
            nickname = string.Empty;
            return false;
        }

        nickname = currentNickname.Length <= maxLength ? currentNickname : currentNickname[..maxLength];
        return true;
    }
}
