internal static class AcControls
{
    internal static readonly string[] Modes = ["Auto", "Cool", "Dry", "Fan", "Heat"];
    internal static readonly string[] Fans = ["Auto", "Speed 1", "Low", "Medium-low", "Medium", "Medium-high", "High", "Turbo", "Quiet"];
    internal static readonly string[] Sleep = ["Off", "Standard", "Elderly", "Child"];
    internal static readonly Dictionary<string, string> Features = new()
    {
        ["ECO"] = "Eco", ["healthy"] = "Health", ["screen"] = "Display", ["beepSwitch"] = "Beep",
    };

    private static bool Seven(Unit unit) => unit.State.ContainsKey("windSpeed7Gear") && unit.State.ContainsKey("windSpeedAutoSwitch");
    internal static int FanValue(Unit unit) => Seven(unit) ? unit.Get("windSpeedAutoSwitch") == 1 ? 0 : unit.Get("windSpeed7Gear")
        : unit.Get("turbo") == 1 ? 7 : unit.Get("silenceSwitch") == 1 ? 8 : unit.Get("windSpeed");
    internal static int[] FanOptions(Unit unit)
    {
        if (Seven(unit)) return [0, 1, 2, 3, 4, 5, 6, 7];
        if (!unit.State.ContainsKey("windSpeed")) return [];
        var values = new List<int> { 0, 2, 3, 4, 5, 6 };
        if (unit.State.ContainsKey("silenceSwitch")) values.Add(8);
        if (unit.State.ContainsKey("turbo")) values.Add(7);
        return values.ToArray();
    }

    internal static (int Value, string Label)[] Airflow(Unit unit, string axis)
    {
        if (unit.Get(axis + "Direction") is not (>= 1 and <= 4 or >= 8 and <= 13)) return [];
        string[] positions = axis == "vertical"
            ? ["Top", "Upper", "Middle", "Lower", "Bottom"] : ["Left", "Center-left", "Center", "Center-right", "Right"];
        return [(1, "Swing"), (8, "Stop"), .. positions.Select((label, index) => (index + 9, label))];
    }

    internal static Dictionary<string, int> Desired(Unit unit, string key, int value)
    {
        if (!unit.Online || !unit.Supported) throw new TclError("This AC is offline or its controls are unavailable.");
        var desired = new Dictionary<string, int>();
        void Reset(params string[] keys)
        {
            foreach (var name in keys)
                if (unit.State.ContainsKey(name)) desired[name] = 0;
        }
        if (key == "powerSwitch" && value is 0 or 1) return new() { [key] = value };
        if (!unit.On) throw new TclError("Turn on the AC before changing its settings.");
        var mode = unit.Get("workMode");

        switch (key)
        {
            case "targetTemperature" when unit.State.ContainsKey(key) && value >= unit.Min && value <= unit.Max:
                break;
            case "workMode" when mode >= 0 && value >= 0 && value < Modes.Length:
                Reset("ECO", "turbo", "sleep");
                break;
            case "fan" when mode != 2 && FanOptions(unit).Contains(value):
                Reset("ECO");
                if (Seven(unit))
                {
                    desired["windSpeedAutoSwitch"] = value == 0 ? 1 : 0;
                    desired["windSpeed7Gear"] = value;
                    return desired;
                }
                Reset("highTemperatureWind", "turbo", "silenceSwitch");
                if (value == 7) desired["turbo"] = 1;
                if (value == 8) desired["silenceSwitch"] = 1;
                desired["windSpeed"] = value == 7 ? 6 : value == 8 ? 2 : value;
                return desired;
            case "verticalDirection" or "horizontalDirection":
                var axis = key[..^"Direction".Length];
                if (!Airflow(unit, axis).Any(option => option.Value == value)) throw Unavailable();
                if (unit.State.ContainsKey(axis + "Switch")) desired[axis + "Switch"] = value == 1 ? 1 : 0;
                break;
            case "sleep" when unit.Get(key) is >= 0 and <= 3 && value is >= 0 and <= 3 && (value == 0 || mode is 1 or 4):
                break;
            default:
                if (!Features.ContainsKey(key) || unit.Get(key) is not (0 or 1) || value is not (0 or 1)) throw Unavailable();
                if (key == "ECO" && value == 1)
                {
                    if (mode != 1) throw Unavailable();
                    Reset("turbo");
                }
                break;
        }

        desired[key] = value;
        return desired;
    }

    private static TclError Unavailable() => new("This setting is unavailable for the AC’s current state.");
}
