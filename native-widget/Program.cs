using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Windows.Widgets.Providers;
using WidgetHelper;

internal static class Program
{
    [MTAThread]
    private static void Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (args.Length == 0 || args[0] != "-RegisterProcessAsComServer")
        {
            Provider.OpenAccount();
            return;
        }

        Provider.IsComServer = true;

        using var registration = RegistrationManager<Provider>.RegisterProvider();
        using var lifetime = registration.GetDisposedEvent();
        lifetime.WaitOne();
    }
}

[ComVisible(true)]
[ComDefaultInterface(typeof(IWidgetProvider))]
[Guid("9177304E-DFF7-46EA-B4A5-F97914448DD5")]
public sealed class Provider : IWidgetProvider
{
    private static readonly AccountSession Session = new();
    private static readonly ConcurrentDictionary<string, Instance> Instances = new();
    private static readonly System.Threading.Timer Poller = new(_ =>
    {
        foreach (var (id, instance) in Instances)
            if (instance.Active && instance.View == "main") Schedule(id, instance, "refresh", polling: true);
    }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));

    private sealed class Instance
    {
        public readonly SemaphoreSlim Queue = new(1, 1);
        public volatile bool Active;
        public volatile string View = "main";
        public string Selected = "";
    }

    private static Instance RestoreInstance(string id)
    {
        try
        {
            var widgets = WidgetManager.GetDefault()?.GetWidgetInfos();
            var info = widgets?.FirstOrDefault(item => item.WidgetContext.Id == id);
            return new Instance { Selected = info?.CustomState ?? "" };
        }
        catch (COMException) { return new Instance(); }
    }

    private static int accountOpen;
    internal static void OpenAccount()
    {
        if (Interlocked.Exchange(ref accountOpen, 1) != 0) return;
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var window = new AccountWindow();
                Application.Run(window);
            }
            finally { Volatile.Write(ref accountOpen, 0); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!IsComServer) thread.Join();
    }

    internal static bool IsComServer { get; set; }
    public void CreateWidget(WidgetContext context) =>
        Schedule(context.Id, Instances.GetOrAdd(context.Id, _ => new Instance()), "refresh");

    public void Activate(WidgetContext context)
    {
        var instance = Instances.GetOrAdd(context.Id, RestoreInstance);
        instance.Active = true;
        Schedule(context.Id, instance, "refresh", polling: true);
    }

    public void Deactivate(string id) { if (Instances.TryGetValue(id, out var instance)) instance.Active = false; }
    public void DeleteWidget(string id, string customState) => Instances.TryRemove(id, out _);

    public void OnWidgetContextChanged(WidgetContextChangedArgs args)
    {
        if (Instances.TryGetValue(args.WidgetContext.Id, out var instance))
            Schedule(args.WidgetContext.Id, instance, "refresh", polling: true);
    }

    public void OnActionInvoked(WidgetActionInvokedArgs args)
    {
        if (args.Verb == "open")
        {
            OpenAccount();
            return;
        }
        var id = args.WidgetContext.Id;
        Schedule(id, Instances.GetOrAdd(id, RestoreInstance), args.Verb);
    }

    private static void Schedule(string id, Instance instance, string verb, bool polling = false)
    {
        _ = Task.Run(async () =>
        {
            if (polling)
            {
                if (!await instance.Queue.WaitAsync(0)) return;
            }
            else await instance.Queue.WaitAsync();
            try
            {
                if (!Instances.TryGetValue(id, out var active) || active != instance) return;
                await Session.Queue.WaitAsync();
                CardUpdate update;
                try { update = await GetCard(verb, instance.Selected); }
                finally { Session.Queue.Release(); }
                if (update.Selected.Length > 0) instance.Selected = update.Selected;
                instance.View = update.IsMenu ? "options" : "main";
                Publish(id, instance, update.Template);
            }
            catch
            {
                instance.View = "main";
                Publish(id, instance, Cards.Message("Windows could not read the saved account. Open Account to reconnect.").Template);
            }
            finally { instance.Queue.Release(); }
        });
    }

    private static async Task<CardUpdate> GetCard(string verb, string previous)
    {
        var cloud = await Session.Get();
        if (cloud is null) return Cards.Message("Open Account to sign in to TCL Home.");
        try
        {
            var units = await cloud.Devices();
            if (units.Length == 0) return Cards.Message("Pair an air conditioner in TCL Home, then refresh.");
            var parts = verb.Split(':');
            var operation = parts[0];
            var encodedId = operation == "options" ? parts.ElementAtOrDefault(2) : parts.ElementAtOrDefault(1);
            var id = encodedId is null ? previous : Uri.UnescapeDataString(encodedId);
            var unit = units.FirstOrDefault(item => item.Id == id) ?? units[0];

            if (operation == "next") return Cards.Dashboard(units[(Array.IndexOf(units, unit) + 1) % units.Length], units.Length);
            if (operation == "options" && id == unit.Id)
            {
                var page = parts[1];
                if (page == "more") return Cards.Settings(unit);
                if (page == "energy")
                {
                    try { return Cards.Energy(unit, await cloud.Energy(unit)); }
                    catch (TclError error) { return Cards.Dashboard(unit, units.Length, error.Message); }
                }
                return Cards.Options(unit, page);
            }
            if (operation == "set")
            {
                if (id != unit.Id || parts.Length != 4 || !int.TryParse(parts[3], out var value))
                    return Cards.Dashboard(unit, units.Length, "That AC or setting is no longer available.");
                try
                {
                    var result = await cloud.Control(unit, parts[2], value);
                    return Cards.Dashboard(result.Unit, units.Length, result.Confirmed ? null : "Waiting for confirmation from TCL.");
                }
                catch (TclError error) { return Cards.Dashboard(unit, units.Length, error.Message); }
            }
            return Cards.Dashboard(unit, units.Length);
        }
        catch (TclError error) { return Cards.Message(error.Message); }
    }

    private static void Publish(string id, Instance instance, string template)
    {
        if (!Instances.TryGetValue(id, out var current) || current != instance) return;
        try
        {
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(id)
            {
                Template = template, Data = "{}", CustomState = instance.Selected
            });
        }
        catch (COMException) { /* The host may have closed while the request was running. */ }
    }
}
