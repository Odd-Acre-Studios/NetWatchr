using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.App.ViewModels;

/// <summary>A number box for one of a command's arguments, kept in its range.</summary>
public sealed partial class ArgumentControl(ArgumentInfo argument) : ObservableObject
{
    public ArgumentInfo Argument { get; } = argument;

    public string Label => Argument.Label;

    public decimal Min => Argument.Min;

    public decimal Max => Argument.Max;

    [ObservableProperty]
    public partial decimal Value { get; set; } = argument.Default;
}

/// <summary>
/// One command of the selected process's table, as a control: what it does, where it runs, its arguments, and Run.
/// Made from the game's own description (its hello), so it offers exactly what F1 offers.
/// </summary>
public sealed partial class CommandControl : ObservableObject
{
    private readonly Action<CommandControl> _run;

    public CommandControl(CommandInfo command, Action<CommandControl> run)
    {
        Command = command;
        _run = run;
        foreach (ArgumentInfo argument in command.Args)
            Arguments.Add(new ArgumentControl(argument));
    }

    public CommandInfo Command { get; }

    public string Name => Command.Name;

    public string Description => Command.Description;

    public string Place => Command.RunsHere ? "runs in this process" : "runs on the server";

    public ObservableCollection<ArgumentControl> Arguments { get; } = [];

    public IReadOnlyDictionary<string, int> Values => Arguments.ToDictionary(a => a.Argument.Name, a => (int)Math.Round(a.Value));

    [RelayCommand]
    private void Run() => _run(this);
}
