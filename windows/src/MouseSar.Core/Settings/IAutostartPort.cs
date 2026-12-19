namespace MouseSar.Core.Settings;

/// <summary>
/// The Windows 任务计划 (Task Scheduler) as seen by Mouse SAR: one task, registered from a task XML definition.
/// The real adapter lives in MouseSar.App; tests use a fake.
/// </summary>
public interface IAutostartPort
{
    bool IsRegistered { get; }

    /// <summary>Creates the task, or replaces it if it already exists.</summary>
    void Register(string taskXml);

    void Unregister();
}
