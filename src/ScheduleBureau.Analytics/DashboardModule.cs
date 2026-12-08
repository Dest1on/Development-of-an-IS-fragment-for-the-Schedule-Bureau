using ScheduleBureau.Contracts;

namespace ScheduleBureau.Analytics;

public sealed class DashboardModule : IFunctionalModule
{
    public string Id => "analytics.dashboard";

    public async Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken)
    {
        var catalog = context.Analytics ?? throw new InvalidOperationException("Analytics data source is missing.");
        var faculties = context.CanChooseFaculty
            ? await context.Faculties.ListAsync("", FacultySort.NameAscending, cancellationToken)
            : [];
        var dashboard = new DashboardView(catalog, faculties);
        try
        {
            await dashboard.InitializeAsync(cancellationToken);
            return dashboard;
        }
        catch
        {
            dashboard.Dispose();
            throw;
        }
    }
}
