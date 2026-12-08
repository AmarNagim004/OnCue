using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using OnCue.Core.Storage;

namespace OnCue.Core.Planner;

/// <summary>
/// The Plan tab's data: tasks, projects, notes, routines and the routines' daily ticks. Loaded once into memory
/// and written through to the platform store (so it follows the account like everything else). Raises
/// <see cref="Changed"/> after every write.
/// </summary>
public sealed class PlannerStore(IKeyValueStore storage, TimeProvider clock)
{
    public const string TasksCollection = "tasks";
    public const string ProjectsCollection = "projects";
    public const string NotesCollection = "notes";
    public const string RoutinesCollection = "routines";
    public const string RoutineDaysCollection = "routinedays";
    public const string SprintsCollection = "sprints";

    /// <summary>Every collection this store owns (account sync reloads the store when one of them changed).</summary>
    public static readonly IReadOnlyList<string> Collections =
        [TasksCollection, ProjectsCollection, NotesCollection, RoutinesCollection, RoutineDaysCollection, SprintsCollection];

    /// <summary>Ticks older than this are dropped at start-up.</summary>
    public const int KeepRoutineDays = 35;

    private readonly Dictionary<Guid, PlanTask> _tasks = [];
    private readonly Dictionary<Guid, PlanProject> _projects = [];
    private readonly Dictionary<Guid, PlanNote> _notes = [];
    private readonly Dictionary<Guid, Routine> _routines = [];
    private readonly Dictionary<string, RoutineDay> _days = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Sprint> _sprints = [];
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    /// <summary>A reload reads again at most this often when saves keep landing meanwhile.</summary>
    private const int MaxReloadAttempts = 3;

    /// <summary>How many writes have finished (see <see cref="WriteStorageAsync"/>).</summary>
    private long _written;

    public bool IsLoaded { get; private set; }

    public event Action? Changed;

    /// <summary>
    /// A repeating task was ticked off and its next one made (done, next), after <see cref="Changed"/>. The next one
    /// looks just like the task that was ticked, so the UI says where it went.
    /// </summary>
    public event Action<PlanTask, PlanTask>? Repeated;

    public Task EnsureLoadedAsync() => IsLoaded ? Task.CompletedTask : LoadAsync(force: false);

    /// <summary>Reads everything from storage again (account sync wrote changes from another device).</summary>
    public Task ReloadAsync() => LoadAsync(force: true);

    private async Task LoadAsync(bool force)
    {
        await _loadGate.WaitAsync().ConfigureAwait(false);
        var stale = new List<string>();
        try
        {
            if (IsLoaded && !force)
            {
                return;
            }

            // A save that lands while we read (a tick during a sync's reload) would be overwritten in memory with what
            // we read before it: then read again. Saves update the lists after their write, under the same lock.
            for (var attempt = 0; ; attempt++)
            {
                var before = Interlocked.Read(ref _written);
                var tasks = await ReadAsync(TasksCollection, CoreJson.Default.PlanTask).ConfigureAwait(false);
                var projects = await ReadAsync(ProjectsCollection, CoreJson.Default.PlanProject).ConfigureAwait(false);
                var notes = await ReadAsync(NotesCollection, CoreJson.Default.PlanNote).ConfigureAwait(false);
                var routines = await ReadAsync(RoutinesCollection, CoreJson.Default.Routine).ConfigureAwait(false);
                var days = await ReadAsync(RoutineDaysCollection, CoreJson.Default.RoutineDay).ConfigureAwait(false);
                var sprints = await ReadAsync(SprintsCollection, CoreJson.Default.Sprint).ConfigureAwait(false);
                var oldest = Today.AddDays(-KeepRoutineDays);
                lock (_gate)
                {
                    if (Interlocked.Read(ref _written) != before && attempt < MaxReloadAttempts)
                    {
                        stale.Clear();
                        continue;
                    }

                    _tasks.Clear();
                    _projects.Clear();
                    _notes.Clear();
                    _routines.Clear();
                    _days.Clear();
                    _sprints.Clear();
                    foreach (var s in sprints)
                    {
                        _sprints[s.Id] = s;
                    }

                    foreach (var t in tasks)
                    {
                        _tasks[t.Id] = t;
                    }

                    foreach (var p in projects)
                    {
                        _projects[p.Id] = p;
                    }

                    foreach (var n in notes)
                    {
                        _notes[n.Id] = n;
                    }

                    foreach (var r in routines)
                    {
                        _routines[r.Id] = r;
                    }

                    foreach (var d in days)
                    {
                        if (d.Date < oldest || !_routines.ContainsKey(d.RoutineId))
                        {
                            stale.Add(d.Id);
                        }
                        else
                        {
                            _days[d.Id] = d;
                        }
                    }

                    IsLoaded = true;
                }

                break;
            }
        }
        finally
        {
            _loadGate.Release();
        }

        if (stale.Count > 0)
        {
            await WriteStorageAsync(RoutineDaysCollection, [], stale).ConfigureAwait(false);
        }

        Changed?.Invoke();
    }

    private async Task<List<T>> ReadAsync<T>(string collection, JsonTypeInfo<T> type)
    {
        var list = new List<T>();
        foreach (var json in await storage.GetAllAsync(collection).ConfigureAwait(false))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, type) is { } item)
                {
                    list.Add(item);
                }
            }
            catch (JsonException)
            {
                // One unreadable document doesn't take the rest down.
            }
        }

        return list;
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    // ---------------------------------------------------------------- Reads

    public IReadOnlyList<PlanTask> Tasks
    {
        get
        {
            lock (_gate)
            {
                return _tasks.Values.ToList();
            }
        }
    }

    /// <summary>Projects in creation order (finished ones too: filter on <see cref="PlanProject.Archived"/>).</summary>
    public IReadOnlyList<PlanProject> Projects
    {
        get
        {
            lock (_gate)
            {
                return _projects.Values.OrderBy(p => p.CreatedAt).ToList();
            }
        }
    }

    public IReadOnlyList<PlanProject> ActiveProjects => Projects.Where(p => !p.Archived).ToList();

    /// <summary>Every project tag in use, the most used first.</summary>
    public IReadOnlyList<string> Tags => PlanTags.InUse(Projects);

    /// <summary>Pinned first, then the most recently edited.</summary>
    public IReadOnlyList<PlanNote> Notes
    {
        get
        {
            lock (_gate)
            {
                return _notes.Values.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.UpdatedAt).ToList();
            }
        }
    }

    public IReadOnlyList<Routine> Routines
    {
        get
        {
            lock (_gate)
            {
                return _routines.Values.OrderBy(r => r.CreatedAt).ToList();
            }
        }
    }

    public PlanTask? GetTask(Guid id)
    {
        lock (_gate)
        {
            return _tasks.GetValueOrDefault(id);
        }
    }

    public PlanProject? GetProject(Guid id)
    {
        lock (_gate)
        {
            return _projects.GetValueOrDefault(id);
        }
    }

    public PlanNote? GetNote(Guid id)
    {
        lock (_gate)
        {
            return _notes.GetValueOrDefault(id);
        }
    }

    public Routine? GetRoutine(Guid id)
    {
        lock (_gate)
        {
            return _routines.GetValueOrDefault(id);
        }
    }

    /// <summary>Open tasks for <paramref name="today"/>: planned for it or overdue.</summary>
    public IReadOnlyList<PlanTask> OpenForToday(DateOnly today) =>
        PlanOrder.Sort(Tasks.Where(t => !t.IsDone && t.Date is { } d && d <= today));

    /// <summary>Tasks ticked off on <paramref name="day"/> (local time).</summary>
    public IReadOnlyList<PlanTask> DoneOn(DateOnly day, TimeZoneInfo zone) =>
        Tasks.Where(t => t.CompletedAt is { } at && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime) == day)
            .OrderByDescending(t => t.CompletedAt)
            .ToList();

    /// <summary>Open tasks planned for exactly <paramref name="day"/>.</summary>
    public IReadOnlyList<PlanTask> OpenOn(DateOnly day) => PlanOrder.Sort(Tasks.Where(t => !t.IsDone && t.Date == day));

    /// <summary>Open tasks after <paramref name="today"/> up to and including <paramref name="until"/>, by day.</summary>
    public IReadOnlyList<IGrouping<DateOnly, PlanTask>> Upcoming(DateOnly today, DateOnly until) =>
        Tasks.Where(t => !t.IsDone && t.Date is { } d && d > today && d <= until)
            .OrderBy(t => t.Date)
            .GroupBy(t => t.Date!.Value)
            .Select(g => (IGrouping<DateOnly, PlanTask>)new Group(g.Key, PlanOrder.Sort(g)))
            .ToList();

    /// <summary>Open tasks without a day and without a project.</summary>
    public IReadOnlyList<PlanTask> Anytime() => PlanOrder.Sort(Tasks.Where(t => !t.IsDone && t.Date is null && t.ProjectId is null));

    public IReadOnlyList<PlanTask> InProject(Guid projectId) => Tasks.Where(t => t.ProjectId == projectId).ToList();

    /// <summary>
    /// Every task (open and done) of the active projects tagged <paramref name="tag"/>, board lanes and sprints
    /// included: the Plan tab's tag view lists them as plain tasks.
    /// </summary>
    public IReadOnlyList<PlanTask> WithTag(string tag)
    {
        var projects = ActiveProjects.Where(p => PlanTags.Has(p, tag)).Select(p => p.Id).ToHashSet();
        return Tasks.Where(t => t.ProjectId is { } id && projects.Contains(id)).ToList();
    }

    public IReadOnlyList<PlanTask> ForEvent(string eventId) =>
        PlanOrder.Sort(Tasks.Where(t => t.EventId == eventId)).OrderBy(t => t.IsDone).ToList();

    /// <summary>How many tasks each event has and how many are done, for the marks on the calendar (one pass over the tasks).</summary>
    public IReadOnlyDictionary<string, TaskTally> EventTasks()
    {
        lock (_gate)
        {
            return _tasks.Values.Where(t => t.EventId is not null)
                .GroupBy(t => t.EventId!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => new TaskTally(g.Count(t => t.IsDone), g.Count()), StringComparer.Ordinal);
        }
    }

    /// <summary>One event's tally (<see cref="EventTasks()"/>).</summary>
    public TaskTally EventTasks(string eventId)
    {
        lock (_gate)
        {
            var done = 0;
            var total = 0;
            foreach (var t in _tasks.Values)
            {
                if (t.EventId == eventId)
                {
                    total++;
                    done += t.IsDone ? 1 : 0;
                }
            }

            return new TaskTally(done, total);
        }
    }

    public IReadOnlyList<PlanNote> NotesIn(Guid? projectId) => Notes.Where(n => n.ProjectId == projectId).ToList();

    /// <summary>
    /// Notes for Today (M24): pinned ones first (also a project's), then the most recently changed general notes;
    /// at most <paramref name="max"/>. Notes of archived projects stay away.
    /// </summary>
    public IReadOnlyList<PlanNote> NotesForToday(int max)
    {
        var archived = Projects.Where(p => p.Archived).Select(p => p.Id).ToHashSet();
        return Notes
            .Where(n => n.ProjectId is not { } p || (n.Pinned && !archived.Contains(p)))
            .OrderByDescending(n => n.Pinned)
            .ThenByDescending(n => n.UpdatedAt)
            .Take(Math.Max(0, max))
            .ToList();
    }

    /// <summary>
    /// The notes linked to a task, in link order: only notes that still exist and are in the task's project (a note
    /// moved elsewhere or deleted simply drops out; its id stays in <see cref="PlanTask.NoteIds"/> harmlessly).
    /// </summary>
    public IReadOnlyList<PlanNote> LinkedNotes(PlanTask task)
    {
        if (task.ProjectId is not { } project || task.NoteIds.Count == 0)
        {
            return [];
        }

        lock (_gate)
        {
            return task.NoteIds.Distinct()
                .Select(id => _notes.GetValueOrDefault(id))
                .Where(n => n is not null && n.ProjectId == project)
                .Select(n => n!)
                .ToList();
        }
    }

    /// <summary>The tasks a note is linked to (same project only), open ones first.</summary>
    public IReadOnlyList<PlanTask> TasksLinkedTo(Guid noteId)
    {
        if (GetNote(noteId) is not { ProjectId: { } project })
        {
            return [];
        }

        var linked = Tasks.Where(t => t.ProjectId == project && t.NoteIds.Contains(noteId)).ToList();
        return PlanOrder.Sort(linked.Where(t => !t.IsDone)).Concat(linked.Where(t => t.IsDone).OrderByDescending(t => t.CompletedAt)).ToList();
    }

    /// <summary>Links or unlinks a note and a task (both must be in the same project to show up).</summary>
    public async Task<PlanTask?> SetNoteLinkAsync(Guid taskId, Guid noteId, bool linked)
    {
        if (GetTask(taskId) is not { } task || task.NoteIds.Contains(noteId) == linked)
        {
            return null;
        }

        // Unlinking also drops ids of notes that are gone, so the list doesn't collect dead links.
        var ids = linked
            ? task.NoteIds.Append(noteId).ToList()
            : task.NoteIds.Where(id => id != noteId && GetNote(id) is not null).ToList();
        return await SaveTaskAsync(task with { NoteIds = ids }).ConfigureAwait(false);
    }

    public ProjectProgress ProgressOf(Guid projectId, DateOnly today, TimeZoneInfo zone) =>
        ProjectProgress.From(InProject(projectId), today, zone);

    public IReadOnlyList<Guid> CheckedOn(Guid routineId, DateOnly day)
    {
        lock (_gate)
        {
            return _days.GetValueOrDefault(RoutineDay.IdFor(routineId, day))?.Checked ?? [];
        }
    }

    // ---------------------------------------------------------------- Tasks

    /// <summary>Adds or replaces a task (stamps it; a blank title is not saved).</summary>
    public async Task<PlanTask> SaveTaskAsync(PlanTask task)
    {
        var now = clock.GetUtcNow();
        var saved = Stamp(FollowDay(task), now);
        await PutAsync(TasksCollection, saved.Id.ToString(), JsonSerializer.Serialize(saved, CoreJson.Default.PlanTask), () => _tasks[saved.Id] = saved)
            .ConfigureAwait(false);
        return saved;
    }

    /// <summary>A reminder on the task's own day moves along when the task gets another day.</summary>
    private PlanTask FollowDay(PlanTask task) =>
        task is { Reminder: { } reminder, Date: { } to } && GetTask(task.Id) is { Date: { } from } before
        && before.Reminder == reminder && reminder.Date == from && to != from
            ? task with { Reminder = reminder with { Date = to } }
            : task;

    private static PlanTask Stamp(PlanTask task, DateTimeOffset now) => task with
    {
        Title = task.Title.Trim(),
        Notes = string.IsNullOrWhiteSpace(task.Notes) ? null : task.Notes,
        // Planned for a day again: it's no longer "back from" an earlier one.
        CarriedOverFrom = task.Date is null ? task.CarriedOverFrom : null,
        NoteIds = task.NoteIds.Distinct().ToList(),
        CreatedAt = task.CreatedAt == default ? now : task.CreatedAt,
        UpdatedAt = now,
    };

    /// <summary>
    /// Saves tasks that went back to their project (<see cref="PlanRollover"/>) in one write, skipping any that were
    /// ticked off or re-planned in the meantime. Returns those saved.
    /// </summary>
    public async Task<IReadOnlyList<PlanTask>> CarryOverAsync(IReadOnlyList<PlanTask> carried)
    {
        var now = clock.GetUtcNow();
        List<PlanTask> saved;
        lock (_gate)
        {
            saved = carried
                .Where(c => _tasks.GetValueOrDefault(c.Id) is { IsDone: false, Date: not null } current && current.Date == c.CarriedOverFrom)
                .Select(c => Stamp(PlanRollover.Carry(_tasks[c.Id]), now))
                .ToList();
        }

        if (saved.Count == 0)
        {
            return saved;
        }

        await WriteStorageAsync(TasksCollection,
            saved.Select(t => new KeyValuePair<string, string>(t.Id.ToString(), JsonSerializer.Serialize(t, CoreJson.Default.PlanTask))).ToList(), [])
            .ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var t in saved)
            {
                _tasks[t.Id] = t;
            }
        }

        Changed?.Invoke();
        return saved;
    }

    /// <summary>Saves several tasks in one write (re-ranking a lane, moving tasks between columns or sprints).</summary>
    public async Task<IReadOnlyList<PlanTask>> SaveTasksAsync(IReadOnlyList<PlanTask> tasks)
    {
        if (tasks.Count == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        var saved = tasks.Select(t => Stamp(FollowDay(t), now)).ToList();
        await WriteStorageAsync(TasksCollection,
            saved.Select(t => new KeyValuePair<string, string>(t.Id.ToString(), JsonSerializer.Serialize(t, CoreJson.Default.PlanTask))).ToList(), [])
            .ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var t in saved)
            {
                _tasks[t.Id] = t;
            }
        }

        Changed?.Invoke();
        return saved;
    }

    /// <summary>
    /// Drag and drop on a board: moves a task into a lane (<see cref="ProjectBoard"/>), before <paramref name="beforeId"/>
    /// or at the end. Into Finished ticks it off; out of Finished opens it again.
    /// </summary>
    public async Task<PlanTask?> MoveTaskAsync(Guid taskId, Guid lane, Guid? beforeId)
    {
        if (GetTask(taskId) is not { ProjectId: { } projectId } task || GetProject(projectId) is not { } project)
        {
            return null;
        }

        var laneTasks = ProjectBoard.InLane(InProject(projectId), project, lane);
        var changed = ProjectBoard.Move(task, project, lane, laneTasks, beforeId, clock.GetUtcNow())
            .Select(t => t.Id == taskId && task.IsDone && !t.IsDone ? LeaveClosedSprint(t) : t)
            .ToList();
        var moved = changed.FirstOrDefault(t => t.Id == taskId);
        if (moved is { IsDone: true } && !task.IsDone)
        {
            changed.AddRange(NextOf(moved));
        }

        var saved = await SaveTasksAsync(changed).ConfigureAwait(false);
        if (moved is { IsDone: true } && !task.IsDone && saved.FirstOrDefault(t => t.Id == TaskRepeat.NextId(taskId)) is { } next)
        {
            Repeated?.Invoke(saved.First(t => t.Id == taskId), next);
        }

        if (moved is { IsDone: false } && task.IsDone)
        {
            await DropNextAsync(task).ConfigureAwait(false);
        }

        return saved.FirstOrDefault(t => t.Id == taskId);
    }

    /// <summary>A board column was removed: its tasks go to <paramref name="to"/> (null: Backlog), after the ones there.</summary>
    public Task<IReadOnlyList<PlanTask>> MoveColumnTasksAsync(Guid projectId, Guid from, Guid? to) =>
        SaveTasksAsync(InProject(projectId).Where(t => t.ColumnId == from).Select(t => t with { ColumnId = to, Rank = null }).ToList());

    public async Task<PlanTask?> SetDoneAsync(Guid id, bool done)
    {
        if (GetTask(id) is not { } task || task.IsDone == done)
        {
            return null;
        }

        if (!done)
        {
            var reopened = await SaveTaskAsync(LeaveClosedSprint(task with { CompletedAt = null })).ConfigureAwait(false);
            await DropNextAsync(task).ConfigureAwait(false);
            return reopened;
        }

        var finished = task with { CompletedAt = clock.GetUtcNow() };
        var saved = await SaveTasksAsync([finished, .. NextOf(finished)]).ConfigureAwait(false);
        if (saved.Count > 1)
        {
            Repeated?.Invoke(saved[0], saved[1]);
        }

        return saved[0];
    }

    /// <summary>The next task of a repeating one that's being ticked off (<see cref="TaskRepeat"/>), unless it's there already.</summary>
    private IEnumerable<PlanTask> NextOf(PlanTask finished) =>
        TaskRepeat.Next(finished, clock.GetLocalNow().DateTime) is { } next && GetTask(next.Id) is null ? [next] : [];

    /// <summary>Ticked off by accident: the next one goes again, unless something was done with it.</summary>
    private async Task DropNextAsync(PlanTask reopened)
    {
        if (reopened.Reminder is { Repeats: true } && GetTask(TaskRepeat.NextId(reopened.Id)) is { IsDone: false } next && next.UpdatedAt == next.CreatedAt)
        {
            await DeleteTaskAsync(next.Id).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A reopened task is no longer part of a sprint that's closed (its history keeps it): otherwise finishing it again
    /// would put it straight into that history instead of on the board.
    /// </summary>
    private PlanTask LeaveClosedSprint(PlanTask task) =>
        task.SprintId is { } id && GetSprint(id) is { IsClosed: true } ? task with { SprintId = null } : task;

    public Task<PlanTask?> DeleteTaskAsync(Guid id) => RemoveAsync(TasksCollection, id, _tasks);

    /// <summary>Removes the tasks ticked off in a project (null: those without a project). Returns them for undo.</summary>
    public async Task<IReadOnlyList<PlanTask>> ClearDoneAsync(Guid? projectId)
    {
        var done = Tasks.Where(t => t.IsDone && t.ProjectId == projectId).ToList();
        if (done.Count == 0)
        {
            return done;
        }

        await WriteStorageAsync(TasksCollection, [], done.Select(t => t.Id.ToString()).ToList()).ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var t in done)
            {
                _tasks.Remove(t.Id);
            }
        }

        Changed?.Invoke();
        return done;
    }

    /// <summary>Puts deleted items back as they were (undo).</summary>
    public async Task RestoreAsync(IReadOnlyList<PlanTask> tasks, IReadOnlyList<PlanNote>? notes = null, PlanProject? project = null, IReadOnlyList<Sprint>? sprints = null)
    {
        var now = clock.GetUtcNow();
        if (sprints is { Count: > 0 })
        {
            var restored = sprints.Select(s => s with { UpdatedAt = now }).ToList();
            await WriteStorageAsync(SprintsCollection,
                restored.Select(s => new KeyValuePair<string, string>(s.Id.ToString(), JsonSerializer.Serialize(s, CoreJson.Default.Sprint))).ToList(), [])
                .ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var s in restored)
                {
                    _sprints[s.Id] = s;
                }
            }
        }

        if (project is not null)
        {
            var p = project with { UpdatedAt = now };
            await WriteStorageAsync(ProjectsCollection, [new(p.Id.ToString(), JsonSerializer.Serialize(p, CoreJson.Default.PlanProject))], []).ConfigureAwait(false);
            lock (_gate)
            {
                _projects[p.Id] = p;
            }
        }

        if (tasks.Count > 0)
        {
            var restored = tasks.Select(t => t with { UpdatedAt = now }).ToList();
            await WriteStorageAsync(TasksCollection,
                restored.Select(t => new KeyValuePair<string, string>(t.Id.ToString(), JsonSerializer.Serialize(t, CoreJson.Default.PlanTask))).ToList(), [])
                .ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var t in restored)
                {
                    _tasks[t.Id] = t;
                }
            }
        }

        if (notes is { Count: > 0 })
        {
            var restored = notes.Select(n => n with { UpdatedAt = now }).ToList();
            await WriteStorageAsync(NotesCollection,
                restored.Select(n => new KeyValuePair<string, string>(n.Id.ToString(), JsonSerializer.Serialize(n, CoreJson.Default.PlanNote))).ToList(), [])
                .ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var n in restored)
                {
                    _notes[n.Id] = n;
                }
            }
        }

        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- Projects

    public async Task<PlanProject> SaveProjectAsync(PlanProject project)
    {
        var now = clock.GetUtcNow();
        var saved = project with
        {
            Name = project.Name.Trim(),
            Emoji = string.IsNullOrWhiteSpace(project.Emoji) ? null : project.Emoji.Trim(),
            Match = string.IsNullOrWhiteSpace(project.Match) ? null : project.Match.Trim(),
            Color = Calendars.EventColors.Normalize(project.Color),
            Tags = PlanTags.Normalize(project.Tags),
            CreatedAt = project.CreatedAt == default ? now : project.CreatedAt,
            UpdatedAt = now,
        };
        await PutAsync(ProjectsCollection, saved.Id.ToString(), JsonSerializer.Serialize(saved, CoreJson.Default.PlanProject), () => _projects[saved.Id] = saved)
            .ConfigureAwait(false);
        return saved;
    }

    /// <summary>Deletes a project with its tasks, notes and sprints. Returns what was removed, for undo.</summary>
    public async Task<(PlanProject Project, IReadOnlyList<PlanTask> Tasks, IReadOnlyList<PlanNote> Notes, IReadOnlyList<Sprint> Sprints)?> DeleteProjectAsync(Guid id)
    {
        if (GetProject(id) is not { } project)
        {
            return null;
        }

        var tasks = InProject(id);
        var notes = NotesIn(id);
        var sprints = SprintsOf(id);
        await WriteStorageAsync(TasksCollection, [], tasks.Select(t => t.Id.ToString()).ToList()).ConfigureAwait(false);
        await WriteStorageAsync(NotesCollection, [], notes.Select(n => n.Id.ToString()).ToList()).ConfigureAwait(false);
        if (sprints.Count > 0)
        {
            await WriteStorageAsync(SprintsCollection, [], sprints.Select(s => s.Id.ToString()).ToList()).ConfigureAwait(false);
        }

        await WriteStorageAsync(ProjectsCollection, [], [id.ToString()]).ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var t in tasks)
            {
                _tasks.Remove(t.Id);
            }

            foreach (var n in notes)
            {
                _notes.Remove(n.Id);
            }

            foreach (var s in sprints)
            {
                _sprints.Remove(s.Id);
            }

            _projects.Remove(id);
        }

        Changed?.Invoke();
        return (project, tasks, notes, sprints);
    }

    // ---------------------------------------------------------------- Notes

    public async Task<PlanNote> SaveNoteAsync(PlanNote note)
    {
        var now = clock.GetUtcNow();
        var saved = note with
        {
            Title = note.Title.Trim(),
            Body = string.IsNullOrWhiteSpace(note.Body) ? null : note.Body.TrimEnd(),
            CreatedAt = note.CreatedAt == default ? now : note.CreatedAt,
            UpdatedAt = now,
        };
        await PutAsync(NotesCollection, saved.Id.ToString(), JsonSerializer.Serialize(saved, CoreJson.Default.PlanNote), () => _notes[saved.Id] = saved)
            .ConfigureAwait(false);
        return saved;
    }

    public Task<PlanNote?> DeleteNoteAsync(Guid id) => RemoveAsync(NotesCollection, id, _notes);

    // ---------------------------------------------------------------- Sprints

    /// <summary>A project's sprints, oldest first.</summary>
    public IReadOnlyList<Sprint> SprintsOf(Guid projectId)
    {
        lock (_gate)
        {
            return _sprints.Values.Where(s => s.ProjectId == projectId).OrderBy(s => s.Start).ThenBy(s => s.CreatedAt).ToList();
        }
    }

    public Sprint? GetSprint(Guid id)
    {
        lock (_gate)
        {
            return _sprints.GetValueOrDefault(id);
        }
    }

    /// <summary>The project's running sprint, if any (the most recently started, should two devices both have started one).</summary>
    public Sprint? ActiveSprint(Guid projectId) =>
        SprintsOf(projectId).Where(s => s.IsActive).OrderByDescending(s => s.StartedAt).FirstOrDefault();

    public IReadOnlyList<PlanTask> InSprint(Guid sprintId) => Tasks.Where(t => t.SprintId == sprintId).ToList();

    /// <summary>
    /// A sprint's tasks for its numbers and history: for a closed one as they stood when it was closed
    /// (<see cref="Sprint.Entries"/>), otherwise the tasks in it now.
    /// </summary>
    public IReadOnlyList<PlanTask> SprintTasks(Sprint sprint) =>
        sprint.IsClosed && sprint.Entries.Count > 0
            ? sprint.Entries.Select(e => new PlanTask
            {
                Id = e.TaskId,
                Title = e.Title,
                Points = e.Points,
                CompletedAt = e.CompletedAt,
                ProjectId = sprint.ProjectId,
                SprintId = sprint.Id,
            }).ToList()
            : InSprint(sprint.Id);

    public async Task<Sprint> SaveSprintAsync(Sprint sprint)
    {
        var now = clock.GetUtcNow();
        var saved = sprint with
        {
            Name = sprint.Name.Trim(),
            Goal = string.IsNullOrWhiteSpace(sprint.Goal) ? null : sprint.Goal.Trim(),
            End = sprint.End < sprint.Start ? sprint.Start : sprint.End,
            CreatedAt = sprint.CreatedAt == default ? now : sprint.CreatedAt,
            UpdatedAt = now,
        };
        await PutAsync(SprintsCollection, saved.Id.ToString(), JsonSerializer.Serialize(saved, CoreJson.Default.Sprint), () => _sprints[saved.Id] = saved)
            .ConfigureAwait(false);
        return saved;
    }

    /// <summary>
    /// Sets which of the project's tasks are in a sprint (planning it): the chosen ones join, the others that were in
    /// it go back to the backlog.
    /// </summary>
    public Task<IReadOnlyList<PlanTask>> SetSprintTasksAsync(Guid sprintId, IReadOnlySet<Guid> taskIds)
    {
        if (GetSprint(sprintId) is not { } sprint)
        {
            return Task.FromResult<IReadOnlyList<PlanTask>>([]);
        }

        var changed = InProject(sprint.ProjectId)
            .Where(t => (t.SprintId == sprintId) != taskIds.Contains(t.Id))
            .Select(t => t with { SprintId = taskIds.Contains(t.Id) ? sprintId : null })
            .ToList();
        return SaveTasksAsync(changed);
    }

    /// <summary>Starts a planned sprint. Null when another sprint of the project is still running.</summary>
    public async Task<Sprint?> StartSprintAsync(Guid id)
    {
        if (GetSprint(id) is not { IsPlanned: true } sprint || ActiveSprint(sprint.ProjectId) is not null)
        {
            return null;
        }

        return await SaveSprintAsync(sprint with { StartedAt = clock.GetUtcNow() }).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes a running sprint and records how its tasks stood (<see cref="Sprint.Entries"/>). Its finished tasks stay
    /// in it (they make its velocity); the unfinished ones go to <paramref name="moveOpenTo"/> (a planned sprint of the
    /// same project, keeping their column) or, when null, back to the Backlog lane.
    /// </summary>
    public async Task<Sprint?> CloseSprintAsync(Guid id, Guid? moveOpenTo)
    {
        if (GetSprint(id) is not { IsActive: true } sprint)
        {
            return null;
        }

        var target = moveOpenTo is { } t && GetSprint(t) is { IsPlanned: true } next && next.ProjectId == sprint.ProjectId ? next.Id : (Guid?)null;
        var tasks = InSprint(id);
        await SaveTasksAsync(tasks.Where(x => !x.IsDone)
            .Select(x => target is null ? x with { SprintId = null, ColumnId = null, Rank = null } : x with { SprintId = target })
            .ToList()).ConfigureAwait(false);
        return await SaveSprintAsync(sprint with
        {
            ClosedAt = clock.GetUtcNow(),
            Entries = tasks.Select(x => new SprintEntry
            {
                TaskId = x.Id,
                Title = x.Title,
                Points = x.Points,
                CompletedAt = x.CompletedAt,
                MovedTo = x.IsDone ? null : target,
            }).ToList(),
        }).ConfigureAwait(false);
    }

    /// <summary>Deletes a sprint; its tasks go back to the backlog.</summary>
    public async Task<Sprint?> DeleteSprintAsync(Guid id)
    {
        await SaveTasksAsync(InSprint(id).Select(t => t with { SprintId = null }).ToList()).ConfigureAwait(false);
        return await RemoveAsync(SprintsCollection, id, _sprints).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Routines

    public async Task<Routine> SaveRoutineAsync(Routine routine)
    {
        var now = clock.GetUtcNow();
        var saved = routine with
        {
            Name = routine.Name.Trim(),
            Emoji = string.IsNullOrWhiteSpace(routine.Emoji) ? null : routine.Emoji.Trim(),
            Color = Calendars.EventColors.Normalize(routine.Color),
            Items = routine.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text)).Select(i => i with { Text = i.Text.Trim() }).ToList(),
            Days = routine.Days.Distinct().Order().ToList(),
            CreatedAt = routine.CreatedAt == default ? now : routine.CreatedAt,
            UpdatedAt = now,
        };
        await PutAsync(RoutinesCollection, saved.Id.ToString(), JsonSerializer.Serialize(saved, CoreJson.Default.Routine), () => _routines[saved.Id] = saved)
            .ConfigureAwait(false);
        return saved;
    }

    public async Task<Routine?> DeleteRoutineAsync(Guid id)
    {
        List<string> days;
        lock (_gate)
        {
            days = _days.Values.Where(d => d.RoutineId == id).Select(d => d.Id).ToList();
        }

        if (days.Count > 0)
        {
            await WriteStorageAsync(RoutineDaysCollection, [], days).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var d in days)
                {
                    _days.Remove(d);
                }
            }
        }

        return await RemoveAsync(RoutinesCollection, id, _routines).ConfigureAwait(false);
    }

    /// <summary>Ticks or unticks one item of a routine on a day.</summary>
    public async Task SetCheckedAsync(Guid routineId, DateOnly day, Guid itemId, bool on)
    {
        var id = RoutineDay.IdFor(routineId, day);
        RoutineDay current;
        lock (_gate)
        {
            current = _days.GetValueOrDefault(id) ?? new RoutineDay { Id = id, RoutineId = routineId, Date = day };
        }

        var set = current.Checked.ToList();
        if (on == set.Contains(itemId))
        {
            return;
        }

        if (on)
        {
            set.Add(itemId);
        }
        else
        {
            set.Remove(itemId);
        }

        var saved = current with { Checked = set, UpdatedAt = clock.GetUtcNow() };
        await PutAsync(RoutineDaysCollection, id, JsonSerializer.Serialize(saved, CoreJson.Default.RoutineDay), () => _days[id] = saved).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>Every write of this store goes through here: it counts finished writes, so a reload can tell one landed while it read.</summary>
    private async Task WriteStorageAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes)
    {
        await storage.WriteAsync(collection, puts, deletes).ConfigureAwait(false);
        Interlocked.Increment(ref _written);
    }

    private async Task PutAsync(string collection, string id, string json, Action apply)
    {
        await WriteStorageAsync(collection, [new(id, json)], []).ConfigureAwait(false);
        lock (_gate)
        {
            apply();
        }

        Changed?.Invoke();
    }

    private async Task<T?> RemoveAsync<T>(string collection, Guid id, Dictionary<Guid, T> map)
        where T : class
    {
        T? removed;
        lock (_gate)
        {
            removed = map.GetValueOrDefault(id);
        }

        if (removed is null)
        {
            return null;
        }

        await WriteStorageAsync(collection, [], [id.ToString()]).ConfigureAwait(false);
        lock (_gate)
        {
            map.Remove(id);
        }

        Changed?.Invoke();
        return removed;
    }

    private sealed class Group(DateOnly key, IReadOnlyList<PlanTask> items) : IGrouping<DateOnly, PlanTask>
    {
        public DateOnly Key { get; } = key;

        public IEnumerator<PlanTask> GetEnumerator() => items.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>How open tasks are listed everywhere: starred first, then by day (a carried-over one by the day it came from; no day last), then oldest first.</summary>
public static class PlanOrder
{
    public static IReadOnlyList<PlanTask> Sort(IEnumerable<PlanTask> tasks) =>
        tasks.OrderByDescending(t => t.Starred)
            .ThenBy(t => t.Date ?? t.CarriedOverFrom ?? DateOnly.MaxValue)
            .ThenBy(t => t.CreatedAt)
            .ToList();
}

/// <summary>A project's numbers: how much is done, and what was finished on each of the last seven days.</summary>
public sealed record ProjectProgress(int Open, int Done, int Overdue, IReadOnlyList<int> LastSevenDays)
{
    public int Total => Open + Done;

    /// <summary>0..1; 0 for an empty project.</summary>
    public double Fraction => Total == 0 ? 0 : (double)Done / Total;

    public int DoneThisWeek => LastSevenDays.Sum();

    public static ProjectProgress From(IEnumerable<PlanTask> tasks, DateOnly today, TimeZoneInfo zone)
    {
        var list = tasks.ToList();
        var week = new int[7];
        foreach (var t in list)
        {
            if (t.CompletedAt is { } at)
            {
                var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
                var back = today.DayNumber - day.DayNumber;
                if (back is >= 0 and < 7)
                {
                    week[6 - back]++;
                }
            }
        }

        return new ProjectProgress(
            list.Count(t => !t.IsDone),
            list.Count(t => t.IsDone),
            list.Count(t => !t.IsDone && t.Date is { } d && d < today),
            week);
    }
}
