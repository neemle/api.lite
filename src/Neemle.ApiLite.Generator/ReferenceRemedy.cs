using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ReferenceRemedy
{
    internal const string Text = "fix that assembly or remove the reference";

    internal static string Of(string name, IAssemblySymbol assembly) => name + " (assembly " + assembly.Name + ")";

    internal static Diagnostic Create(
        DiagnosticDescriptor descriptor, Location? site, bool referenced, params object?[] arguments) =>
        referenced
            ? Told(descriptor, site, "; " + Text, arguments)
            : Diagnostic.Create(descriptor, site, arguments);

    internal static Diagnostic Told(
        DiagnosticDescriptor descriptor, Location? site, string tail, params object?[] arguments)
    {
        var message = string.Format(descriptor.MessageFormat.ToString(), arguments).TrimEnd(' ', '.', ';');
        var tailed = new DiagnosticDescriptor(
            descriptor.Id, descriptor.Title, "{0}", descriptor.Category, descriptor.DefaultSeverity,
            descriptor.IsEnabledByDefault, descriptor.Description, descriptor.HelpLinkUri,
            descriptor.CustomTags.ToArray());
        return Diagnostic.Create(tailed, site, message + tail);
    }
}
