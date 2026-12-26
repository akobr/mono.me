using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using _42.Monorepo.Cli.Triggers;
using Microsoft.Extensions.Configuration;

namespace _42.Monorepo.Cli.Configuration
{
    public class ItemOptionsProvider : IItemOptionsProvider
    {
        private readonly Dictionary<string, ItemOptions> _options;

        public ItemOptionsProvider(IConfiguration configuration)
        {
            var items = configuration
                .GetSection(ConfigurationSections.ITEMS)
                .Get<List<ItemOptions>>();

            if (items is null
                || items.Count < 1)
            {
                _options = new Dictionary<string, ItemOptions>();
                return;
            }

            _options = new Dictionary<string, ItemOptions>(StringComparer.OrdinalIgnoreCase);

            foreach (var (index, item) in items.Index())
            {
                // The binder does not respect the nullability of the types.
                if (item.Path is null)
                {
                    throw new InvalidDataException($"{Constants.MONOREPO_CONFIG_JSON}: {ConfigurationSections.ITEMS}[{index}].path: is missing");
                }

                // Such as './docs/site/', which is the item 'docs/site'.
                item.Path = NormalizePath(item.Path);

                if (!_options.TryAdd(item.Path, item))
                {
                    throw new InvalidDataException($"{Constants.MONOREPO_CONFIG_JSON}: the item '{item.Path}' is defined twice.");
                }
            }
        }

        public bool TryGetOptions(string path, [MaybeNullWhen(false)] out ItemOptions? options)
        {
            return _options.TryGetValue(NormalizePath(path), out options);
        }

        public ItemOptions GetOptions(string path)
        {
            return _options.TryGetValue(NormalizePath(path), out var itemOptions)
                ? itemOptions
                : new ItemOptions { Path = path };
        }

        public IEnumerable<ItemOptions> GetAllOptions()
        {
            return _options.Values;
        }

        private static string NormalizePath(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? path : RepositoryPath.Normalize(path);
        }
    }
}
