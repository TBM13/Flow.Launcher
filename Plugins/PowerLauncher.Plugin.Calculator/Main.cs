using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PowerLauncher.Plugin.Calculator.Engine;
using PowerLauncher.Plugin.Calculator.Preview;
using PowerLauncher.PluginSDK;
using PowerLauncher.PluginSDK.Plugins;
using PowerLauncher.PluginSDK.Plugins.Interfaces;

namespace PowerLauncher.Plugin.Calculator;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "999fc3a66fe54b7cbbba439d8e835efe",
        ActionKeywords = [],
        GlobalQueryEnabled = true,
        Name = "Calculator",
        Description = "Perform basic mathematical calculations and bitwise operations.",
        Author = "PowerLauncher",
        Version = "1.0.0",
        Icon = new(() =>
        {
            ResourceDictionary dict = (ResourceDictionary)Application.LoadComponent(
                new Uri("/PowerLauncher.Plugin.Calculator;component/Resources/Icons.xaml", UriKind.Relative));
            return (ImageSource)dict["CalculatorIcon"];
        }),

        Plugin = new Main()
    };
}

public class Main : IPlugin
{
    private PluginInitContext? _context;

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (query.Search.Length < 2)
            yield break;

        Value? value = null;
        Result? errorResult = null;
        try
        {
            value = Evaluator.Evaluate(query.Search);
        }
        catch (Exception e)
        {
            errorResult = new Result
            {
                Title = "Error",
                SubTitle = e.Message,
                Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
                Score = 300,
            };
        }

        if (errorResult is not null)
        {
            yield return errorResult;
            yield break;
        }

        if (value is not { } v)
            yield break;

        string valueString = v.ToString(CultureInfo.InvariantCulture);
        yield return new Result
        {
            Title = valueString,
            AutocompleteText = (true, valueString),
            SubTitle = v.IsDecimal ? string.Empty : $"0x{v.AsInt128():X}",
            Icon = PluginMetadataDefinition.Metadata.Icon!.Value,
            Score = 300,
            CopyText = valueString,
            PreviewPanel = new Lazy<UserControl>(() => new CalculatorPreviewPanel(
                    v,
                    newValue => _context?.Launcher.ChangeQuery(ToQueryText(newValue)),
                    text => _context?.Clipboard.Copy(text)))
        };
    }

    private static string ToQueryText(Int128 value)
    {
        string text = value.ToString(CultureInfo.InvariantCulture);

        // Queries shorter than two characters are ignored by us,
        // so prefix single-digit values with a unary plus (e.g. "+8").
        return text.Length < 2 ? "+" + text : text;
    }
}
