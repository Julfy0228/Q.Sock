using System.Reflection;
using System.Text.RegularExpressions;

namespace Q.Sock.Core.Plugins;

public static class PluginDiscovery
{
    public static bool IsVersion(string? version) =>
        version is not null && Regex.IsMatch(version, "^[0-9A-Za-z][0-9A-Za-z.+-]{0,63}$");

    public static IEnumerable<Type> Find<TPlugin>(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            types = error.Types;
        }

        return types.OfType<Type>().Where(type => type.IsVisible &&
            type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters &&
            typeof(TPlugin).IsAssignableFrom(type));
    }
}
