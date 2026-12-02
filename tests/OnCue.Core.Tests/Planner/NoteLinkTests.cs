using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>Notes linked to tasks: many-to-many, only within the task's project.</summary>
public sealed class NoteLinkTests
{
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 2, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;

    public NoteLinkTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
    }

    [Fact]
    public async Task A_note_links_to_several_tasks_and_a_task_to_several_notes()
    {
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Databases" });
        var erd = await _planner.SaveTaskAsync(new PlanTask { Title = "ERD", ProjectId = project.Id });
        var sql = await _planner.SaveTaskAsync(new PlanTask { Title = "SQL queries", ProjectId = project.Id });
        var lecture = await _planner.SaveNoteAsync(new PlanNote { Title = "Lecture 3", ProjectId = project.Id });
        var brief = await _planner.SaveNoteAsync(new PlanNote { Title = "Assignment brief", ProjectId = project.Id });

        await _planner.SetNoteLinkAsync(erd.Id, lecture.Id, true);
        await _planner.SetNoteLinkAsync(erd.Id, brief.Id, true);
        await _planner.SetNoteLinkAsync(sql.Id, brief.Id, true);
        Assert.Null(await _planner.SetNoteLinkAsync(sql.Id, brief.Id, true)); // already linked: nothing to save

        Assert.Equal(["Lecture 3", "Assignment brief"], _planner.LinkedNotes(_planner.GetTask(erd.Id)!).Select(n => n.Title));
        Assert.Equal(["ERD", "SQL queries"], _planner.TasksLinkedTo(brief.Id).Select(t => t.Title).Order());

        await _planner.SetNoteLinkAsync(erd.Id, brief.Id, false);
        Assert.Equal(["SQL queries"], _planner.TasksLinkedTo(brief.Id).Select(t => t.Title));

        // Survives a restart.
        var again = new PlannerStore(_storage, _clock);
        await again.EnsureLoadedAsync();
        Assert.Equal(["Lecture 3"], again.LinkedNotes(again.GetTask(erd.Id)!).Select(n => n.Title));
    }

    [Fact]
    public async Task Links_only_show_within_the_project_and_drop_deleted_notes()
    {
        var a = await _planner.SaveProjectAsync(new PlanProject { Name = "A" });
        var b = await _planner.SaveProjectAsync(new PlanProject { Name = "B" });
        var task = await _planner.SaveTaskAsync(new PlanTask { Title = "Task", ProjectId = a.Id });
        var moved = await _planner.SaveNoteAsync(new PlanNote { Title = "Moved", ProjectId = a.Id });
        var gone = await _planner.SaveNoteAsync(new PlanNote { Title = "Gone", ProjectId = a.Id });
        await _planner.SetNoteLinkAsync(task.Id, moved.Id, true);
        await _planner.SetNoteLinkAsync(task.Id, gone.Id, true);

        await _planner.SaveNoteAsync(_planner.GetNote(moved.Id)! with { ProjectId = b.Id });
        await _planner.DeleteNoteAsync(gone.Id);
        Assert.Empty(_planner.LinkedNotes(_planner.GetTask(task.Id)!));
        Assert.Empty(_planner.TasksLinkedTo(moved.Id));

        // Moving the note back brings the link back; a task without a project shows none.
        await _planner.SaveNoteAsync(_planner.GetNote(moved.Id)! with { ProjectId = a.Id });
        Assert.Single(_planner.LinkedNotes(_planner.GetTask(task.Id)!));
        Assert.Empty(_planner.LinkedNotes(_planner.GetTask(task.Id)! with { ProjectId = null }));

        // Unlinking cleans out the ids of deleted notes too.
        var saved = await _planner.SetNoteLinkAsync(task.Id, moved.Id, false);
        Assert.Empty(saved!.NoteIds);
    }

    [Fact]
    public void A_task_from_before_links_reads_with_none()
    {
        var task = JsonSerializer.Deserialize("""{"id":"6f1c0f5e-8d0a-4c4e-9a43-2b1f5a0d9e11","title":"Old"}""", CoreJson.Default.PlanTask)!;
        Assert.NotNull(task.NoteIds);
        Assert.Empty(task.NoteIds);
    }
}
