// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace BarUnleashed.App.Services;

/// <summary>
/// Explicit view model to view mapping (no reflection), used for sheet content and any ContentControl
/// that shows a view model. Register with <c>ViewRegistry.Register&lt;MyViewModel, MyView&gt;()</c>.
/// </summary>
public sealed class ViewRegistry : IDataTemplate
{
    private static readonly Dictionary<Type, Func<Control>> Map = new();

    public static void Register<TViewModel, TView>() where TView : Control, new() =>
        Map[typeof(TViewModel)] = static () => new TView();

    public static bool IsRegistered(Type viewModelType) => Map.ContainsKey(viewModelType);

    public Control? Build(object? param)
    {
        if (param is null) return null;
        for (var t = param.GetType(); t is not null; t = t.BaseType)
            if (Map.TryGetValue(t, out var f)) return f();
        return new TextBlock { Text = param.GetType().Name };
    }

    public bool Match(object? data) => data is not null && data is not Control && FindFor(data.GetType());

    private static bool FindFor(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (Map.ContainsKey(t)) return true;
        return false;
    }
}
