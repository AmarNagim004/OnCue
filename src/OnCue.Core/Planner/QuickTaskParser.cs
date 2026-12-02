namespace OnCue.Core.Planner;

/// <summary>What the quick-add field understood. The words it used are left out of <see cref="Title"/>.</summary>
public sealed record QuickTask(string Title, DateOnly? Date, Guid? ProjectId, bool Starred)
{
    public bool Understood => Date is not null || ProjectId is not null || Starred;
}

/// <summary>
/// Reads a typed to-do like "Hand in report friday #Databases !": a day word at the start or end (today, tomorrow,
/// a weekday, next week; English and Dutch, optionally after "on", "by", "for", "op", "voor"), a <c>#project</c>
/// anywhere (matched to a project by name) and a lone <c>!</c> for starred. Anything it doesn't recognise stays in
/// the title, and a title is never emptied: "Tomorrow" on its own stays a to-do called "Tomorrow".
/// </summary>
public static class QuickTaskParser
{
    private static readonly string[] Prepositions = ["on", "by", "before", "for", "due", "op", "voor", "uiterlijk"];

    private static readonly Dictionary<string, DayOfWeek> Weekdays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["monday"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday, ["maandag"] = DayOfWeek.Monday,
        ["tuesday"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday, ["tues"] = DayOfWeek.Tuesday, ["dinsdag"] = DayOfWeek.Tuesday,
        ["wednesday"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday, ["woensdag"] = DayOfWeek.Wednesday,
        ["thursday"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday, ["thur"] = DayOfWeek.Thursday, ["thurs"] = DayOfWeek.Thursday, ["donderdag"] = DayOfWeek.Thursday,
        ["friday"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday, ["vrijdag"] = DayOfWeek.Friday,
        ["saturday"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday, ["zaterdag"] = DayOfWeek.Saturday,
        ["sunday"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday, ["zondag"] = DayOfWeek.Sunday,
    };

    public static QuickTask Parse(string? input, DateOnly today, IReadOnlyList<PlanProject> projects)
    {
        var words = (input ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0)
        {
            return new QuickTask("", null, null, false);
        }

        // ! (starred): a lone exclamation mark, or several.
        var starred = false;
        for (var i = words.Count - 1; i >= 0 && words.Count > 1; i--)
        {
            if (words[i].All(c => c == '!'))
            {
                starred = true;
                words.RemoveAt(i);
            }
        }

        // #project
        Guid? project = null;
        for (var i = 0; i < words.Count && words.Count > 1; i++)
        {
            if (words[i].Length > 1 && words[i][0] == '#' && FindProject(words[i][1..], projects) is { } p)
            {
                project = p.Id;
                words.RemoveAt(i);
                break;
            }
        }

        // A day word at the end ("... friday", "... on friday", "... next week"), else at the start.
        DateOnly? date = null;
        if (words.Count >= 3 && TwoWords(words[^2], words[^1], today) is { } endPair)
        {
            date = endPair;
            words.RemoveRange(words.Count - 2, 2);
            DropPreposition(words);
        }
        else if (words.Count >= 2 && OneWord(words[^1], today) is { } endWord)
        {
            date = endWord;
            words.RemoveAt(words.Count - 1);
            DropPreposition(words);
        }
        else if (words.Count >= 3 && TwoWords(words[0], words[1], today) is { } startPair)
        {
            date = startPair;
            words.RemoveRange(0, 2);
        }
        else if (words.Count >= 2 && OneWord(words[0], today) is { } startWord)
        {
            date = startWord;
            words.RemoveAt(0);
        }

        return new QuickTask(string.Join(' ', words), date, project, starred);
    }

    /// <summary>The project a tag means: same name without spaces, else the only one starting with it.</summary>
    public static PlanProject? FindProject(string tag, IReadOnlyList<PlanProject> projects)
    {
        var key = Squash(tag);
        if (key.Length == 0)
        {
            return null;
        }

        var active = projects.Where(p => !p.Archived).ToList();
        var exact = active.FirstOrDefault(p => Squash(p.Name) == key);
        if (exact is not null)
        {
            return exact;
        }

        var prefix = active.Where(p => Squash(p.Name).StartsWith(key, StringComparison.Ordinal)).ToList();
        return prefix.Count == 1 ? prefix[0] : null;
    }

    private static string Squash(string s) =>
        new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static void DropPreposition(List<string> words)
    {
        if (words.Count > 1 && Prepositions.Contains(Clean(words[^1]), StringComparer.Ordinal))
        {
            words.RemoveAt(words.Count - 1);
        }
    }

    private static DateOnly? OneWord(string raw, DateOnly today)
    {
        var word = Clean(raw);
        return word switch
        {
            "today" or "tod" or "vandaag" => today,
            "tomorrow" or "tmr" or "tmrw" or "morgen" => today.AddDays(1),
            "overmorgen" => today.AddDays(2),
            _ => Weekdays.TryGetValue(word, out var day) ? Next(today, day) : null,
        };
    }

    /// <summary>"next week" / "volgende week" (Monday of next week) and "next friday" / "volgende vrijdag".</summary>
    private static DateOnly? TwoWords(string first, string second, DateOnly today)
    {
        if (Clean(first) is not ("next" or "volgende"))
        {
            return null;
        }

        var word = Clean(second);
        if (word == "week")
        {
            return Next(today, DayOfWeek.Monday);
        }

        return Weekdays.TryGetValue(word, out var day) ? Next(today, day) : null;
    }

    /// <summary>The next such weekday after today (today itself has its own word).</summary>
    private static DateOnly Next(DateOnly today, DayOfWeek day)
    {
        var ahead = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(ahead == 0 ? 7 : ahead);
    }

    private static string Clean(string word) => word.Trim(',', '.', ';', ':').ToLowerInvariant();
}
