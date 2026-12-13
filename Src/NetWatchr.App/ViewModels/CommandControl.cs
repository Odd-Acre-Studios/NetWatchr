using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.App.ViewModels;

/// <summary>One named value of a choice (Off, On; Passive, Hotspot), as a button; the current one is highlighted.</summary>
public sealed partial class OptionButton(ArgumentControl owner, int value, string label) : ObservableObject
{
    public int Value { get; } = value;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    [RelayCommand]
    private void Choose() => owner.Choose(Value);
}

/// <summary>A value tested often, as a button: one click, that exact value (Matt, 2026-12-13: no 99 or 101).</summary>
public sealed partial class PresetButton(ArgumentControl owner, int value) : ObservableObject
{
    public int Value { get; } = value;

    public string Label { get; } = value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [RelayCommand]
    private void Choose() => owner.Value = Value;
}

/// <summary>
/// One argument of a command as a control: a choice (a button per named value), a slider that snaps to its step with
/// buttons for the values tested most and a box for any exact value, or a number box. It follows the game's current
/// value (from its samples, however it was set) until Matt changes it; once the command runs, it follows again.
/// </summary>
public sealed partial class ArgumentControl : ObservableObject
{
    private readonly Action<ArgumentControl, int> _chose;
    private bool _following;

    public ArgumentControl(ArgumentInfo argument, Action<ArgumentControl, int> chose)
    {
        Argument = argument;
        _chose = chose;
        Value = argument.Default;
        for (int i = 0; i < argument.OptionNames.Count && argument.IsChoice; i++)
            Options.Add(new OptionButton(this, argument.Min + i, argument.OptionNames[i]));
        foreach (int preset in argument.PresetValues.Where(p => p >= argument.Min && p <= argument.Max))
            Presets.Add(new PresetButton(this, preset));
        Edited = false;
        ShowCurrent();
    }

    public ArgumentInfo Argument { get; }

    public string Label => Argument.Label;

    public decimal Min => Argument.Min;

    public decimal Max => Argument.Max;

    public double SliderMin => Argument.Min;

    public double SliderMax => Argument.Max;

    public double Step => Argument.Step;

    public bool IsChoice => Argument.IsChoice;

    public bool IsSlider => Argument.IsSlider;

    public bool IsNumber => !IsChoice && !IsSlider;

    public ObservableCollection<OptionButton> Options { get; } = [];

    public ObservableCollection<PresetButton> Presets { get; } = [];

    /// <summary>Whether Matt changed it since it last followed the game (then it stops following until it runs).</summary>
    public bool Edited { get; private set; }

    [ObservableProperty]
    public partial decimal Value { get; set; }

    /// <summary>The slider's position: the value snapped to its step (any exact value is still the box's).</summary>
    public double SliderValue
    {
        get => (double)Value;
        set => Value = Math.Clamp(Argument.Min + (decimal)Math.Round((value - Argument.Min) / Argument.Step) * Argument.Step, Min, Max);
    }

    partial void OnValueChanged(decimal value)
    {
        if (!_following)
            Edited = true;
        OnPropertyChanged(nameof(SliderValue));
        ShowCurrent();
    }

    /// <summary>The game's current value: shown, unless Matt is changing it.</summary>
    public void Follow(int? current)
    {
        if (current is not int value || Edited || Value == value)
            return;
        _following = true;
        Value = value;
        _following = false;
    }

    /// <summary>After the command ran: follow the game again.</summary>
    public void Sent() => Edited = false;

    public void Choose(int value)
    {
        Value = value;
        _chose(this, value);
    }

    private void ShowCurrent()
    {
        foreach (OptionButton option in Options)
            option.IsCurrent = option.Value == (int)Value;
    }
}

/// <summary>
/// One command of the selected process's table, as a control: what it does, where it runs, its arguments, and Run.
/// Made from the game's own description (its hello), so it offers exactly what F1 offers. A command whose one argument
/// is a choice runs when a choice is clicked, with no Run button.
/// </summary>
public sealed partial class CommandControl : ObservableObject
{
    private readonly Action<CommandControl> _run;

    public CommandControl(CommandInfo command, Action<CommandControl> run)
    {
        Command = command;
        _run = run;
        foreach (ArgumentInfo argument in command.Args)
            Arguments.Add(new ArgumentControl(argument, (_, _) =>
            {
                if (RunsOnChoice)
                    Run();
            }));
    }

    public CommandInfo Command { get; }

    public string Name => Command.Name;

    public string Description => Command.Description;

    public string Place => Command.RunsHere ? "runs in this process" : "runs on the server";

    public ObservableCollection<ArgumentControl> Arguments { get; } = [];

    /// <summary>One argument, a choice: clicking a choice runs the command.</summary>
    public bool RunsOnChoice => Arguments.Count == 1 && Arguments[0].IsChoice;

    public bool ShowRun => !RunsOnChoice;

    public IReadOnlyDictionary<string, int> Values => Arguments.ToDictionary(a => a.Argument.Name, a => (int)Math.Round(a.Value));

    /// <summary>Shows the game's current values (from its latest sample).</summary>
    public void Follow(Func<string, string, int?> current)
    {
        foreach (ArgumentControl argument in Arguments)
            argument.Follow(current(Name, argument.Argument.Name));
    }

    [RelayCommand]
    private void Run()
    {
        _run(this);
        foreach (ArgumentControl argument in Arguments)
            argument.Sent();
    }
}
