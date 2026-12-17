namespace SimpleAgent.Hosting;

/// <summary>Stores reviewed templates and their future triggers.</summary>
internal interface IWorkScheduler
{
    /// <summary>Inserts or replaces a schedule and its frozen template.</summary>
    /// <param name="schedule">Validated trigger.</param>
    /// <param name="template">Reviewed snapshot.</param>
    void Schedule(WorkSchedule schedule, WorkItem template);

    /// <summary>Lists pending triggers in due order.</summary>
    ScheduleListing InspectSchedules();

    /// <summary>Removes future triggers.</summary>
    /// <param name="name">Scheduled template name.</param>
    void Unschedule(string name);

    /// <summary>Removes only the reviewed occurrence of the current trigger.</summary>
    /// <param name="snapshot">Trigger shown to the user.</param>
    void Unschedule(WorkSchedule snapshot);
}
