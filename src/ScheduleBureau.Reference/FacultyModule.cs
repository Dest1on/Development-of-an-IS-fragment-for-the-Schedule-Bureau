using ScheduleBureau.Contracts;

namespace ScheduleBureau.Reference;

public sealed class FacultyModule : IFunctionalModule
{
    public string Id => "reference.faculties";

    public async Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken)
    {
        var view = new FacultyView(context.Faculties, context.FacultyEditing);
        try
        {
            await view.InitializeAsync(cancellationToken);
            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }
}
