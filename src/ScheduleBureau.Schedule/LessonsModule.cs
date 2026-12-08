using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

public sealed class LessonsModule(string id) : IFunctionalModule
{
    public string Id => id;

    public Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken) =>
        LessonsView.OpenAsync(id, context.Schedule ?? throw new InvalidOperationException("Schedule access is missing."),
            cancellationToken);
}
