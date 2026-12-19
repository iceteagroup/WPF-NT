// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Ported from the Wisej Relay CRM (Services/ToneExtensions.cs).

using System.Windows.Controls;
using RelayCrm.Data;

namespace RelayCrm.Services;

/// <summary>
/// Maps the UI-neutral <see cref="Tone"/> of the shared services to the tones of the modern controls (chips, meters,
/// timelines, KPI tiles), and the lifecycle stages, deal stages and task states to their tones.
/// </summary>
public static class Tones
{
    public static ChipTone ToChip(this Tone tone) => Parse<ChipTone>(tone);

    public static MeterTone ToMeter(this Tone tone) => Parse<MeterTone>(tone);

    public static TimelineTone ToTimeline(this Tone tone) => Parse<TimelineTone>(tone);

    public static KpiTone ToKpi(this Tone tone) => Parse<KpiTone>(tone);

    private static T Parse<T>(Tone tone) where T : struct => Enum.TryParse(tone.ToString(), out T value) ? value : default;

    /// <summary>Adds the chip tones of the lifecycle stage names to <paramref name="map"/> (DataGridViewChipColumn.ToneMap).</summary>
    public static void AddStageTones(IDictionary<string, ChipTone> map)
    {
        foreach (LifecycleStage stage in Enum.GetValues<LifecycleStage>())
        {
            map[stage.ToString()] = StageTone(stage).ToChip();
        }
    }

    /// <summary>Adds the chip tones of the task status texts ("Overdue", "Due soon", "Done", "Open") to <paramref name="map"/>.</summary>
    public static void AddTaskStatusTones(IDictionary<string, ChipTone> map)
    {
        map["Overdue"] = ChipTone.Danger;
        map["Due soon"] = ChipTone.Warning;
        map["Done"] = ChipTone.Success;
        map["Open"] = ChipTone.Primary;
    }

    /// <summary>Adds the chip tones of the deal stages (Won, Lost and the open stages) to <paramref name="map"/>.</summary>
    public static void AddDealStageTones(IDictionary<string, ChipTone> map)
    {
        Notify.Try(() =>
        {
            foreach (StageItem stage in LookupService.Stages())
            {
                map[stage.Name] = DealStageTone(stage.IsWon, stage.IsLost).ToChip();
            }
        }, "Loading the stages");
    }

    /// <summary>The tone of a DealRow.CloseTone name ("Warning", "Danger", ...).</summary>
    public static Tone ParseTone(string name) => Enum.TryParse(name, out Tone tone) ? tone : Tone.Neutral;

    /// <summary>Lead = Neutral, Prospect = Warning, Customer = Success, Churned = Danger.</summary>
    public static Tone StageTone(LifecycleStage stage) => stage switch
    {
        LifecycleStage.Prospect => Tone.Warning,
        LifecycleStage.Customer => Tone.Success,
        LifecycleStage.Churned => Tone.Danger,
        _ => Tone.Neutral,
    };

    /// <summary>The tone of a lifecycle stage name of a list row.</summary>
    public static Tone StageTone(string stage) => Enum.TryParse(stage, out LifecycleStage value) ? StageTone(value) : Tone.Neutral;

    /// <summary>Won = Success, Lost = Danger, other stages Primary.</summary>
    public static Tone DealStageTone(bool isWon, bool isLost) => isWon ? Tone.Success : isLost ? Tone.Danger : Tone.Primary;
}
