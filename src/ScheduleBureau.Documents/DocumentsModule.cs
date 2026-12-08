using ScheduleBureau.Contracts;

namespace ScheduleBureau.Documents;

public sealed class DocumentsModule(string id) : IFunctionalModule
{
    public string Id => id;

    public Task<Control> CreateViewAsync(ModuleContext context, CancellationToken cancellationToken) =>
        DocumentView.OpenAsync(id, context.Documents ?? throw new InvalidOperationException("Document access is missing."),
            cancellationToken);
}
