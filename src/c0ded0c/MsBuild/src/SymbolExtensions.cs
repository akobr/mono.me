using Microsoft.CodeAnalysis;

namespace c0ded0c.MsBuild
{
    public static class SymbolExtensions
    {
        /// <summary>
        /// Gets the name of a symbol as metadata spells it: namespaces and members joined by <c>.</c>,
        /// a nested type joined to its containing type by <c>+</c>, and every part by its metadata name
        /// (a generic type keeps its arity, e.g. <c>System.Collections.Generic.Dictionary`2+KeyCollection</c>).
        /// </summary>
        /// <param name="symbol">The symbol.</param>
        /// <returns>The name; empty for <c>null</c> and the global namespace.</returns>
        public static string GetFullMetadataName(this ISymbol? symbol)
        {
            if (symbol is null || IsGlobalNamespace(symbol))
            {
                return string.Empty;
            }

            var container = symbol.ContainingSymbol;

            if (container is null || IsGlobalNamespace(container) || container is IModuleSymbol || container is IAssemblySymbol)
            {
                return symbol.MetadataName;
            }

            var separator = symbol is ITypeSymbol && container is ITypeSymbol ? "+" : ".";
            return string.Concat(container.GetFullMetadataName(), separator, symbol.MetadataName);
        }

        private static bool IsGlobalNamespace(ISymbol symbol)
        {
            return symbol is INamespaceSymbol { IsGlobalNamespace: true };
        }
    }
}
