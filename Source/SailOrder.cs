using System.Globalization;

namespace valheimCLI;

internal sealed class SailOrder
{
    internal string Speed = "stop";
    internal float Rudder;
    internal float Seconds;

    internal static bool TryParse(string[] args, out SailOrder order)
    {
        order = new SailOrder();
        if (args.Length == 2 && args[1].ToLowerInvariant() == "stop") return true;
        if (args.Length != 4) return false;
        order.Speed = args[1].ToLowerInvariant();
        return order.Speed is "half" or "full" or "slow" or "back"
            && float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out order.Rudder)
            && order.Rudder >= -1 && order.Rudder <= 1
            && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out order.Seconds)
            && order.Seconds > 0 && !float.IsInfinity(order.Seconds);
    }

    internal string? Check(bool owner, bool aboard, bool helm, bool otherUser)
    {
        if (!owner) return "Ship ZDO belongs to another peer or is invalid";
        if (otherUser) return "Another player has the rudder";
        if (!aboard) return "Board the ship first";
        if (!helm && Speed is "slow" or "back") return "Take the rudder to paddle";
        return null;
    }
}
