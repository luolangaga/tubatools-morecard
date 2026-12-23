using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;

namespace MoreCard.Ui;

// A Template may be reused on its dispatcher. Each face gets a new visual tree:
// never cache a parented element or an interaction bound to an instance.
internal static class CachedWidgetArt
{
    [ThreadStatic] private static Dictionary<string,DataTemplate>? _templates;
    internal static FrameworkElement Create(string key,string content)
    {
        var cache=_templates??=new(StringComparer.Ordinal);
        if(!cache.TryGetValue(key,out var t))
            cache[key]=t=(DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"+content+"</DataTemplate>");
        return (FrameworkElement)t.LoadContent();
    }
}
