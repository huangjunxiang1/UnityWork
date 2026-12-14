using System;
using System.Collections.Generic;
using System.Linq;

namespace Shit.Editor
{
    internal sealed class ModuleDependencyRoute
    {
        public GameModuleManifest Provider { get; }
        public GameModuleManifest Consumer { get; }
        public (GameModuleManifest Group, bool Entering)[] Crossings { get; }

        private ModuleDependencyRoute(GameModuleManifest provider, GameModuleManifest consumer,
            GameModuleManifest[] from, GameModuleManifest[] to)
        {
            Provider = provider;
            Consumer = consumer;

            // The chains run from the nearest group to the root. Shared ancestors enclose the whole route.
            int exits = from.Length;
            int entries = to.Length;
            while (exits > 0 && entries > 0 && from[exits - 1] == to[entries - 1])
            {
                exits--;
                entries--;
            }
            Crossings = new (GameModuleManifest Group, bool Entering)[exits + entries];
            for (int i = 0; i < exits; i++)
                Crossings[i] = (from[i], false);
            for (int i = 0; i < entries; i++)
                Crossings[exits + i] = (to[entries - 1 - i], true);
        }

        public static ModuleDependencyRoute[] Build(IEnumerable<GameModuleManifest> modules)
        {
            var entries = modules.ToArray();
            var groups = entries.Where(m => m.IsGroup).ToDictionary(m => m.ModulePath, StringComparer.Ordinal);
            var packages = entries.Where(m => !m.IsGroup).ToDictionary(m => m.Name, StringComparer.Ordinal);
            var parents = packages.Values.ToDictionary(m => m, m => Ancestors(m).ToArray());
            var routes = new List<ModuleDependencyRoute>();
            foreach (var consumer in packages.Values)
            {
                foreach (string dependency in consumer.Dependencies)
                {
                    var provider = packages[dependency];
                    routes.Add(new ModuleDependencyRoute(provider, consumer, parents[provider], parents[consumer]));
                }
            }
            return routes.OrderBy(route => route.Provider.ModulePath, StringComparer.Ordinal)
                .ThenBy(route => route.Consumer.ModulePath, StringComparer.Ordinal).ToArray();

            IEnumerable<GameModuleManifest> Ancestors(GameModuleManifest entry)
            {
                while (!string.IsNullOrEmpty(entry.GroupPath))
                {
                    entry = groups[entry.GroupPath];
                    yield return entry;
                }
            }
        }
    }
}
