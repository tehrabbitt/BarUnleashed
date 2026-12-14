// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;
using BarUnleashed.App.Pages.Apps;
using BarUnleashed.App.Pages.Tools;

namespace BarUnleashed.App.Tests;

public class SettingsFormTests
{
    private const string Schema = """
        {
          "format_version": 1,
          "version": 3,
          "fields": {
            "wrap": { "label": "Wrap", "type": "boolean", "default": false },
            "count": { "label": "Count", "type": "integer", "default": 10, "min": 0, "max": 50, "step": 5 },
            "title": { "label": "Title", "type": "string", "default": "Hi", "min_length": 1, "max_length": 4 },
            "mode": { "label": "Mode", "type": "enum", "default": "b", "options": [ { "value": "a", "label": "A" }, { "value": "b", "label": "B" } ] },
            "tint": { "label": "Tint", "type": "color", "default": "#ff8800" },
            "at": { "label": "At", "type": "time", "default": "07:30" },
            "where": { "label": "Where", "type": "geolocation", "default": { "mode": "auto", "name": "Auto" } },
            "more": { "label": "More", "type": "group", "fields": {
                "secret": { "label": "Secret", "type": "string", "default": "", "sensitive": true } } },
            "future": { "label": "Future", "type": "hologram", "default": { "x": 1 } }
          }
        }
        """;

    [Fact]
    public void Schema_maps_every_type_to_a_field()
    {
        var form = SettingsForm.Parse(Schema);
        Assert.Equal(3, form.Version);
        Assert.Collection(form.Fields,
            f => Assert.IsType<BooleanField>(f),
            f => Assert.IsType<IntegerField>(f),
            f => Assert.IsType<StringField>(f),
            f => Assert.IsType<EnumField>(f),
            f => Assert.IsType<ColorField>(f),
            f => Assert.IsType<TimeField>(f),
            f => Assert.IsType<GeolocationField>(f),
            f => Assert.IsType<GroupField>(f),
            f => Assert.IsType<UnsupportedField>(f));
        Assert.True(((StringField)form.All.First(f => f.Key == "secret")).Sensitive);
        Assert.Equal("Count", form.Fields[1].Label);
    }

    [Fact]
    public void Defaults_round_trip_to_values()
    {
        var values = SettingsForm.Parse(Schema).ToValues();
        Assert.False(values["wrap"]!.GetValue<bool>());
        Assert.Equal(10, values["count"]!.GetValue<long>());
        Assert.Equal("Hi", values["title"]!.GetValue<string>());
        Assert.Equal("b", values["mode"]!.GetValue<string>());
        Assert.Equal("#FF8800", values["tint"]!.GetValue<string>());
        Assert.Equal("07:30", values["at"]!.GetValue<string>());
        Assert.Equal("auto", values["where"]!["mode"]!.GetValue<string>());
        Assert.Null(values["where"]!["lat"]);
        Assert.Equal("", values["more"]!["secret"]!.GetValue<string>());
        Assert.Equal(1, values["future"]!["x"]!.GetValue<int>());
    }

    [Fact]
    public void Device_values_load_and_come_back_unchanged()
    {
        var device = JsonNode.Parse("""
            {"wrap":true,"count":25,"title":"Yo","mode":"a","tint":"#00AC3480","at":"21:05:09",
             "where":{"mode":"fixed","name":"Oslo","lat":59.91,"lon":10.75},"more":{"secret":"abc"},"future":{"x":2}}
            """)!.AsObject();
        var form = SettingsForm.Parse(Schema);
        form.Load(device);
        Assert.True(form.IsValid);
        Assert.True(JsonNode.DeepEquals(device, form.ToValues()));
    }

    [Fact]
    public void Wrong_or_missing_values_fall_back_to_defaults()
    {
        var form = SettingsForm.Parse(Schema);
        form.Load(JsonNode.Parse("""{"wrap":"yes","mode":"zzz","tint":"red","at":"25:00","where":{"mode":"moon"}}""")!.AsObject());
        var v = form.ToValues();
        Assert.False(v["wrap"]!.GetValue<bool>());
        Assert.Equal("b", v["mode"]!.GetValue<string>());
        Assert.Equal("#FF8800", v["tint"]!.GetValue<string>());
        Assert.Equal("07:30", v["at"]!.GetValue<string>());
        Assert.Equal("auto", v["where"]!["mode"]!.GetValue<string>());
        Assert.Equal(10, v["count"]!.GetValue<long>());
    }

    [Fact]
    public void Validation_follows_the_firmware_limits()
    {
        var form = SettingsForm.Parse(Schema);
        var count = (IntegerField)form.Fields[1];
        var title = (StringField)form.Fields[2];
        var tint = (ColorField)form.Fields[4];
        var at = (TimeField)form.Fields[5];
        var where = (GeolocationField)form.Fields[6];

        count.Text = "55";
        Assert.NotNull(count.Error);
        count.Text = "x";
        Assert.NotNull(count.Error);
        count.Text = "45";
        Assert.Null(count.Error);
        count.IncrementCommand.Execute(null);
        Assert.Equal("50", count.Text);
        count.IncrementCommand.Execute(null);
        Assert.Equal("50", count.Text);
        count.Text = "12";
        count.DecrementCommand.Execute(null);
        Assert.Equal("10", count.Text);

        title.Value = "";
        Assert.Equal(AppsStrings.FieldRequired, title.Error);
        title.Value = "ééé";
        Assert.NotNull(title.Error);
        title.Value = "éé";
        Assert.Null(title.Error);

        tint.Text = "#12345";
        Assert.NotNull(tint.Error);
        tint.Text = "#12345678";
        Assert.Null(tint.Error);

        at.Text = "7:30";
        Assert.NotNull(at.Error);
        at.Text = "23:59:59";
        Assert.Null(at.Error);

        where.IsAuto = false;
        where.LatText = "91";
        where.LonText = "10";
        Assert.NotNull(where.Error);
        where.LatText = "-33.8688";
        where.LonText = "151.2093";
        Assert.Null(where.Error);
        where.Name = "";
        Assert.NotNull(where.Error);
        where.Name = "Sydney";

        Assert.True(form.IsValid);
        title.Value = "toolong";
        Assert.False(form.IsValid);
        form.ResetToDefaults();
        Assert.True(form.IsValid);
        Assert.Equal("Hi", title.Value);
        Assert.True(where.IsAuto);
    }

    [Fact]
    public void Group_values_nest_and_depth_is_limited()
    {
        var deep = """{"version":1,"fields":{"a":{"label":"A","type":"group","fields":{"b":{"label":"B","type":"group","fields":{"c":{"label":"C","type":"group","fields":{"d":{"label":"D","type":"group","fields":{"e":{"label":"E","type":"group","fields":{"x":{"label":"X","type":"boolean","default":true}}}}}}}}}}}}}""";
        var form = SettingsForm.Parse(deep);
        var depthFour = form.All.Single(f => f.Key == "e");
        Assert.IsType<UnsupportedField>(depthFour);
        Assert.Equal(4, depthFour.Depth);
    }

    [Fact]
    public void List_form_with_id_and_title_is_tolerated()
    {
        var form = SettingsForm.Parse("""{"version":1,"fields":[{"id":"show","type":"boolean","title":"Show","default":true}]}""");
        var f = Assert.IsType<BooleanField>(Assert.Single(form.Fields));
        Assert.Equal("show", f.Key);
        Assert.Equal("Show", f.Label);
        Assert.True(form.ToValues()["show"]!.GetValue<bool>());
    }

    [Fact]
    public void Changes_raise_the_form_event()
    {
        var form = SettingsForm.Parse(Schema);
        var raised = 0;
        form.Changed += (_, _) => raised++;
        ((BooleanField)form.Fields[0]).Value = true;
        ((StringField)form.All.First(f => f.Key == "secret")).Value = "s";
        Assert.Equal(2, raised);
    }

    [Theory]
    [InlineData("1.2.0", "1.10.0", -1)]
    [InlineData("2.0.0", "2.0.0", 0)]
    [InlineData("3.1", "3.0.9", 1)]
    public void Versions_compare_numerically(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(InstallErrors.CompareVersions(a, b)));
}

public class StorageGuardTests
{
    [Theory]
    [InlineData("/ext/user_assets/my.app/file.png", false, true)]
    [InlineData("/ext/user_assets/draw_tool", false, true)]
    [InlineData("/ext/user_assets", false, false)]
    [InlineData("/ext/user_assets", true, true)]
    [InlineData("/ext/apps_assets/shared/sounds/a.snd", false, false)]
    [InlineData("/ext/apps_assets/shared/sounds/a.snd", true, true)]
    [InlineData("/ext/log.txt", false, false)]
    [InlineData("/ext", true, false)]
    [InlineData("/ext/user_assets/../apps_data", true, false)]
    [InlineData("/ext/user_assets/bad name", false, false)]
    [InlineData("/ext/user_assetsX/a", false, false)]
    [InlineData("/int/user_assets/a", true, false)]
    public void Modify_is_limited_to_the_user_area(string path, bool unlocked, bool expected) =>
        Assert.Equal(expected, StorageGuard.CanModify(path, unlocked));

    [Theory]
    [InlineData("/ext/user_assets", false, true)]
    [InlineData("/ext", false, false)]
    [InlineData("/ext", true, true)]
    [InlineData("/ext/apps_data", false, false)]
    public void Create_is_limited_to_the_user_area(string dir, bool unlocked, bool expected) =>
        Assert.Equal(expected, StorageGuard.CanCreateIn(dir, unlocked));

    [Fact]
    public void Names_and_paths_are_checked()
    {
        Assert.Equal("/ext/user_assets/a.b", StorageGuard.Combine("/ext/user_assets/", "a.b"));
        Assert.Null(StorageGuard.Combine("/ext/user_assets", ".."));
        Assert.Null(StorageGuard.Combine("/ext/user_assets", "a/b"));
        Assert.Null(StorageGuard.Combine("/ext/user_assets", "sp ace"));
        Assert.Null(StorageGuard.Combine("/ext/user_assets", new string('a', 250)));
        Assert.Equal("my_photo__1_.png", StorageGuard.SanitizeName("my photo (1).png"));
        Assert.Equal("file", StorageGuard.SanitizeName("..."));
    }

    [Fact]
    public void Parent_and_breadcrumbs()
    {
        Assert.Equal("/ext/user_assets", StorageGuard.Parent("/ext/user_assets/x"));
        Assert.Equal("/ext", StorageGuard.Parent("/ext/user_assets"));
        Assert.Equal("/ext", StorageGuard.Parent("/ext"));
        var crumbs = StorageGuard.Segments("/ext/user_assets/x/");
        Assert.Equal(new[] { "ext", "user_assets", "x" }, crumbs.Select(c => c.Name));
        Assert.Equal("/ext/user_assets/x", crumbs[^1].Path);
    }
}

public class ConsoleGuardTests
{
    [Theory]
    [InlineData("/api/version", "GET", true)]
    [InlineData("/api/apps/settings?app_id=a.b.c", "GET", true)]
    [InlineData("/status", "GET", false)]
    [InlineData("/api/../x", "GET", false)]
    [InlineData("/api/busy/profiles/{slot}", "GET", false)]
    [InlineData("/api/storage/write?path=/ext/a", "POST", false)]
    [InlineData("/api/status/ws", "GET", false)]
    public void Paths_are_validated(string path, string method, bool ok) =>
        Assert.Equal(ok, ConsoleToolViewModel.ValidatePath(path, method) is null);

    [Fact]
    public void Token_values_are_redacted()
    {
        var node = JsonNode.Parse("""{"short_id":"abcd","token":"SECRETSECRET","tokens":[{"token":"X"}],"mode":"key"}""")!;
        Assert.True(ConsoleToolViewModel.Redact(node));
        var text = node.ToJsonString();
        Assert.DoesNotContain("SECRET", text);
        Assert.DoesNotContain("\"X\"", text);
        Assert.Contains("abcd", text);
    }
}
