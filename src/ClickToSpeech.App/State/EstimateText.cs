namespace ClickToSpeech.App.State;

// An estimate shown to the minute, never to the second: "about 47 min" promises no more than
// DurationEstimate can keep (within 10%, spec §7).
public static class EstimateText
{
    public static string Format(TimeSpan duration)
    {
        int minutes = (int)Math.Round(duration.TotalMinutes);
        if (minutes < 1)
        {
            return AppStrings.Get("EstimateUnderOneMinuteText");
        }

        return minutes < 60
            ? string.Format(AppStrings.Get("EstimateMinutesFormat"), minutes)
            : string.Format(AppStrings.Get("EstimateHoursFormat"), minutes / 60, minutes % 60);
    }

    // The audio a conversion has written, the "12 min" of spec §4.5's "12 min of 47 min". Whole
    // minutes done, so it never runs ahead of the audio.
    public static string FormatWritten(TimeSpan duration)
    {
        int minutes = (int)duration.TotalMinutes;
        return minutes < 60
            ? string.Format(AppStrings.Get("DurationMinutesFormat"), minutes)
            : string.Format(AppStrings.Get("DurationHoursFormat"), minutes / 60, minutes % 60);
    }
}
