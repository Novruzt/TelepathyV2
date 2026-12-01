using System;
using TaleWorlds.Library;

namespace TelepathyV2
{
    internal static class MapDistance
    {
        internal static double Between(Vec2 first, Vec2 second)
        {
            double x = (double)first.X - second.X;
            double y = (double)first.Y - second.Y;

            return Math.Sqrt(x * x + y * y);
        }
    }
}
