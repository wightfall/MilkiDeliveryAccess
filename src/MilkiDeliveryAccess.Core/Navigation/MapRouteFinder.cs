using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Navigation
{
    /// <summary>
    /// Finds the way between two places on the map, and the compass direction from one to the other.
    /// </summary>
    public static class MapRouteFinder
    {
        private static readonly string[] Points = { "e", "ne", "n", "nw", "w", "sw", "s", "se" };

        /// <summary>
        /// Returns the places to ride to, in order and ending with <paramref name="to"/>, with as few trips as possible.
        /// Empty when there is no way.
        /// </summary>
        public static List<int> FindRoute(int from, int to, IReadOnlyList<KeyValuePair<int, int>> roads)
        {
            var route = new List<int>();
            if (from == to || roads == null) return route;

            var cameFrom = new Dictionary<int, int> { [from] = from };
            var queue = new Queue<int>();
            queue.Enqueue(from);
            while (queue.Count > 0 && !cameFrom.ContainsKey(to))
            {
                int place = queue.Dequeue();
                for (int i = 0; i < roads.Count; i++)
                {
                    int next;
                    if (roads[i].Key == place) next = roads[i].Value;
                    else if (roads[i].Value == place) next = roads[i].Key;
                    else continue;

                    if (cameFrom.ContainsKey(next)) continue;
                    cameFrom[next] = place;
                    queue.Enqueue(next);
                }
            }

            if (!cameFrom.ContainsKey(to)) return route;
            for (int place = to; place != from; place = cameFrom[place]) route.Add(place);
            route.Reverse();
            return route;
        }

        /// <summary>
        /// Returns n, ne, e, se, s, sw, w or nw for an offset where x grows to the east and y to the north,
        /// or null when there is no offset.
        /// </summary>
        public static string? CompassPoint(float dx, float dy)
        {
            if (Math.Abs(dx) < 0.001f && Math.Abs(dy) < 0.001f) return null;
            int eighth = (int)Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4), MidpointRounding.AwayFromZero);
            return Points[(eighth + 8) % 8];
        }
    }
}
