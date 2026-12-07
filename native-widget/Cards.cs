using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record CardUpdate(string Template, string Selected, bool IsMenu = false);

internal static class Cards
{
    private static readonly Lazy<string> StandbyArtwork = new(() => CardArtwork.Hero(-1, false, -1));
    private static readonly JsonSerializerOptions CardJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static object Text(string text, string size = "Default", string weight = "Default", string alignment = "Left", string color = "Default", string spacing = "Default", int? maxLines = null) =>
        new { type = "TextBlock", text, size, weight, horizontalAlignment = alignment, color, spacing, wrap = true, maxLines };
    private static object Image(string url, string altText, string height) =>
        new { type = "Image", url, altText, height, horizontalAlignment = "Center" };
    private sealed record Button(string type, string title, string verb, string tooltip, bool isEnabled, string style);
    private static Button Action(string title, string verb, string? tooltip = null, bool enabled = true, bool prominent = false) =>
        new("Action.Execute", title, verb, tooltip ?? title, enabled, prominent ? "positive" : "default");
    private static Button Command(Unit unit, string title, string key, int value, string? tooltip = null, bool enabled = true, bool prominent = false) =>
        Action(title, $"set:{Cloud.Encode(unit.Id)}:{key}:{value}", tooltip, enabled, prominent);
    private static Button Menu(Unit unit, string title, string page) => Action(title, $"options:{page}:{Cloud.Encode(unit.Id)}");
    private static object Row(IEnumerable<Button> buttons) => new { type = "ActionSet", spacing = "Small", actions = buttons };
    private static Button Open => Action("Account", "open");
    private static Button Refresh => Action("Refresh", "refresh");

    internal static CardUpdate Message(string message) => Render(
        [Image(StandbyArtwork.Value, "TCLimate air conditioner", "98px"), Text(message, alignment: "Center")],
        [Refresh, Open], "");

    internal static CardUpdate Dashboard(Unit unit, int count, string? notice = null)
    {
        var target = unit.Get("targetTemperature");
        var mode = unit.Get("workMode");
        var status = !unit.Online ? "Offline" : !unit.Supported ? "Unavailable" : !unit.On ? "Standby" :
            mode >= 0 && mode < AcControls.Modes.Length ? AcControls.Modes[mode] : "On";
        var readings = new List<string>();
        if (unit.Indoor is double indoor) readings.Add($"{indoor:0.#}° inside");
        if (unit.Outdoor is double outdoor) readings.Add($"{outdoor:0.#}° outside");
        var fan = AcControls.FanValue(unit);
        var running = unit.Online && unit.Supported && unit.On;
        if (running && fan >= 0 && fan < AcControls.Fans.Length) readings.Add($"{AcControls.Fans[fan]} fan");
        var summary = readings.Count > 0 ? string.Join(" · ", readings) : "No sensor readings";

        var body = new List<object>
        {
            Image(CardArtwork.Hero(target, running, mode), target >= 0 ? $"Set temperature {target} degrees Celsius" : "Set temperature unavailable", "98px"),
            new
            {
                type = "ColumnSet",
                spacing = "Small",
                columns = new[]
                {
                    new { type = "Column", width = "stretch", items = new[] { Text(unit.Name, "Medium", "Bolder", maxLines: 1) } },
                    new { type = "Column", width = "auto", items = new[] { Text(status, weight: "Bolder", alignment: "Right", color: running ? "Accent" : "Default") } },
                },
            },
            Text(summary, "Small", spacing: "Small", maxLines: 2),
        };

        if (unit.Online && unit.Supported)
        {
            body.Add(Row([
                Command(unit, "−", "targetTemperature", target - 1, "Decrease set temperature by one degree", enabled: running && target > unit.Min),
                Command(unit, unit.On ? "Turn off" : "Turn on", "powerSwitch", unit.On ? 0 : 1, prominent: true),
                Command(unit, "+", "targetTemperature", target + 1, "Increase set temperature by one degree", enabled: running && target >= 0 && target < unit.Max),
            ]));
        }
        if (notice is not null) body.Add(Text(notice, "Small", color: "Attention"));

        var actions = new List<Button> { Menu(unit, "Settings", "more"), Menu(unit, "Usage", "energy") };
        if (count > 1) actions.Add(Action("Switch AC", $"next:{Cloud.Encode(unit.Id)}"));
        return Render(body, actions, unit.Id);
    }

    internal static CardUpdate Settings(Unit unit)
    {
        var body = new List<object> { Text("AC settings", "Large", "Bolder"), Text(unit.Name, "Small", spacing: "None") };
        if (!unit.Online || !unit.Supported || !unit.On)
        {
            body.Add(Text("Turn on a supported, online AC to use these settings."));
            return Render(body, [Action("Back", "refresh"), Open], unit.Id, menu: true);
        }

        var primary = new List<Button>();
        if (unit.Get("workMode") >= 0) primary.Add(Menu(unit, "Mode", "mode"));
        if (unit.Get("workMode") != 2 && AcControls.FanOptions(unit).Length > 0) primary.Add(Menu(unit, "Fan", "fan"));
        if (unit.Get("workMode") is 1 or 4 && unit.Get("sleep") is >= 0 and <= 3) primary.Add(Menu(unit, "Sleep", "sleep"));
        if (primary.Count > 0) body.Add(Row(primary));

        var airflow = new List<Button>();
        if (AcControls.Airflow(unit, "vertical").Length > 0) airflow.Add(Menu(unit, "Vertical airflow", "vertical"));
        if (AcControls.Airflow(unit, "horizontal").Length > 0) airflow.Add(Menu(unit, "Horizontal airflow", "horizontal"));
        if (airflow.Count > 0) body.Add(Row(airflow));

        var features = AcControls.Features.Where(item => unit.Get(item.Key) is 0 or 1)
            .Where(item => item.Key != "ECO" || unit.Get("workMode") == 1 || unit.Get(item.Key) == 1)
            .Select(item => Command(unit, item.Value + (unit.Get(item.Key) == 1 ? " off" : " on"), item.Key, 1 - unit.Get(item.Key)));
        foreach (var group in features.Chunk(2)) body.Add(Row(group));
        if (body.Count == 2) body.Add(Text("This model did not report any additional settings."));
        return Render(body, [Action("Back", "refresh"), Open], unit.Id, menu: true);
    }

    internal static CardUpdate Options(Unit unit, string menu)
    {
        if (!unit.On || !unit.Online || !unit.Supported) return Settings(unit);
        (string Title, string Key, (int Value, string Label)[] Options) spec = menu switch
        {
            "mode" when unit.Get("workMode") >= 0 => ("Mode", "workMode", AcControls.Modes.Select((label, index) => (index, label)).ToArray()),
            "fan" when unit.Get("workMode") != 2 => ("Fan speed", "fan", AcControls.FanOptions(unit).Select(i => (i, AcControls.Fans[i])).ToArray()),
            "sleep" when unit.Get("workMode") is 1 or 4 && unit.Get("sleep") is >= 0 and <= 3 =>
                ("Sleep", "sleep", AcControls.Sleep.Select((label, index) => (index, label)).ToArray()),
            "vertical" => ("Vertical airflow", "verticalDirection", AcControls.Airflow(unit, menu)),
            "horizontal" => ("Horizontal airflow", "horizontalDirection", AcControls.Airflow(unit, menu)),
            _ => ("Settings", "", []),
        };
        if (spec.Options.Length == 0) return Settings(unit);
        var current = spec.Key == "fan" ? AcControls.FanValue(unit) : unit.Get(spec.Key);
        var body = new List<object> { Text(spec.Title, "Large", "Bolder"), Text(unit.Name, "Small", spacing: "None") };
        foreach (var group in spec.Options.Chunk(menu is "fan" or "horizontal" ? 2 : 3))
        {
            body.Add(Row(group.Select(option => Command(unit, option.Value == current ? $"{option.Label} ✓" : option.Label,
                spec.Key, option.Value, prominent: option.Value == current))));
        }
        return Render(body, [Menu(unit, "Back", "more")], unit.Id, menu: true);
    }

    internal static CardUpdate Energy(Unit unit, (DateOnly Date, double? Kwh)[] days)
    {
        var total = days.All(day => day.Kwh.HasValue) ? days.Sum(day => day.Kwh) : null;
        static string Kwh(double? value) => value is double number ? $"{number:0.##} kWh" : "No reading";
        var description = string.Join("; ", days.Select(day => $"{day.Date.ToString("ddd", CultureInfo.CurrentCulture)}: {Kwh(day.Kwh)}"));
        var body = new[]
        {
            Text("Electricity", "Large", "Bolder"),
            Text($"Today {Kwh(days[^1].Kwh)} · 7-day total {Kwh(total)}", "Small"),
            Image(CardArtwork.Usage(days), $"Daily electricity usage. {description}", "104px"),
        };
        return Render(body, [Action("Back", "refresh"), Menu(unit, "Reload", "energy")], unit.Id, menu: true);
    }

    private static CardUpdate Render(IEnumerable<object> body, IEnumerable<Button> actions, string selected, bool menu = false) =>
        new(JsonSerializer.Serialize(new { type = "AdaptiveCard", version = "1.5", body, actions }, CardJson), selected, menu);
}
