using System.Globalization;
using ScheduleBureau.Contracts;

namespace ScheduleBureau.Schedule;

internal sealed class AssignmentPicker : CheckedListBox
{
    private readonly LessonOption[] options;
    private readonly string field;
    private readonly AssignmentAccess rights;
    private bool updating;

    public AssignmentPicker(IEnumerable<LessonOption> options, string field, int[] selected, AssignmentAccess rights,
        bool subgroups = false, int[]? selectedParts = null)
    {
        this.options = options.ToArray();
        this.field = field;
        this.rights = rights;
        DisplayMember = nameof(LessonOption.Label);
        CheckOnClick = true;
        IntegralHeight = false;
        Dock = DockStyle.Fill;
        Populate(subgroups, selected, selectedParts);
        ItemCheck += (_, e) => CheckAssignment(e);
    }

    public void ShowSubgroups(bool enabled) => Populate(enabled, SelectedIds(), SelectedParts());

    private void Populate(bool subgroups, int[] selected, int[]? selectedParts)
    {
        var choices = options.Where(option => option.Field == field ||
            (field == "group" && subgroups && option.Field is "group1" or "group2"));
        updating = true;
        BeginUpdate();
        try
        {
            Items.Clear();
            foreach (var group in choices.GroupBy(option => option.Value))
            {
                foreach (var option in group.OrderBy(Part))
                {
                    var position = Array.IndexOf(selected, Id(option));
                    var selectedPart = subgroups && position >= 0 ? selectedParts?[position] ?? 0 : 0;
                    Items.Add(option, position >= 0 && Part(option) == selectedPart);
                }
            }
        }
        finally { EndUpdate(); updating = false; }
    }

    private void CheckAssignment(ItemCheckEventArgs e)
    {
        if (updating || e.CurrentValue == e.NewValue) { return; }
        if (e.NewValue != CheckState.Checked)
        {
            if (!rights.CanRemove) { e.NewValue = e.CurrentValue; }
            return;
        }
        var option = (LessonOption)Items[e.Index];
        var prior = CheckedIndices.Cast<int>().FirstOrDefault(index => index != e.Index &&
            Id((LessonOption)Items[index]) == Id(option), -1);
        if (prior < 0)
        {
            if (!rights.CanAdd) { e.NewValue = e.CurrentValue; }
            return;
        }
        if (!rights.CanChangePart) { e.NewValue = e.CurrentValue; return; }
        updating = true;
        try { SetItemChecked(prior, false); }
        finally { updating = false; }
    }

    public int[] SelectedIds() => CheckedItems.Cast<LessonOption>().Select(Id).ToArray();
    public int[] SelectedParts() => CheckedItems.Cast<LessonOption>().Select(Part).ToArray();

    private static int Id(LessonOption option) => int.Parse(option.Value, CultureInfo.InvariantCulture);
    private static int Part(LessonOption option) => option.Field switch { "group1" => 1, "group2" => 2, _ => 0 };
}
