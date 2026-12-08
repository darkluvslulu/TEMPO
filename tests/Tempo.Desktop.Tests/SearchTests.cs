using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class SearchTests
{
    private static void Add(MainViewModel vm, DateOnly date, string title, string location = "", string notes = "")
    {
        vm.Editor.Open(date);
        vm.Editor.Title = title;
        vm.Editor.Location = location;
        vm.Editor.Description = notes;
        vm.Editor.IsAllDay = true;
        vm.Editor.SaveCommand.Execute(null);
    }

    private static MainViewModel Searchable()
    {
        var vm = new MainViewModel();
        Add(vm, new DateOnly(2031, 3, 4), "Quarterly review", "Harbourview Cafe", "Bring the Zephyr figures");
        Add(vm, new DateOnly(2031, 3, 5), "Zephyr kickoff");
        vm.Search.Open();
        return vm;
    }

    [Fact]
    public void Matches_title_location_and_description_case_insensitively()
    {
        var vm = Searchable();
        vm.Search.Query = "HARBOURVIEW";
        Assert.Equal("Quarterly review", Assert.Single(vm.Search.Results).Title);

        vm.Search.Query = "zephyr";
        Assert.Equal(2, vm.Search.Results.Count);
        Assert.Equal("Zephyr kickoff", vm.Search.Results[0].Title); // title matches rank first
    }

    [Fact]
    public void Every_term_must_match_somewhere()
    {
        var vm = Searchable();
        vm.Search.Query = "quarterly cafe";
        Assert.Single(vm.Search.Results);
        vm.Search.Query = "quarterly nothing";
        Assert.True(vm.Search.ShowEmpty);
    }

    [Fact]
    public void Highlights_matching_runs()
    {
        var vm = Searchable();
        vm.Search.Query = "harbour";
        var hit = Assert.Single(vm.Search.Results);
        Assert.Contains(hit.DetailRuns, r => r.IsMatch && r.Text == "Harbour");
        vm.Search.Query = "quarterly harbour";
        hit = Assert.Single(vm.Search.Results);
        Assert.Contains(hit.TitleRuns, r => r.IsMatch && r.Text == "Quarterly");
        Assert.Equal("Location", hit.DetailLabel);
    }

    [Fact]
    public void Clear_resets_query_and_results()
    {
        var vm = Searchable();
        vm.Search.Query = "zephyr";
        vm.Search.ClearCommand.Execute(null);
        Assert.Equal("", vm.Search.Query);
        Assert.False(vm.Search.HasQuery);
        Assert.Empty(vm.Search.Results);
        Assert.True(vm.Search.IsOpen);
    }

    [Fact]
    public void Result_navigates_to_far_date_and_is_not_duplicated()
    {
        var vm = Searchable();
        vm.Search.Query = "kickoff";
        var hit = Assert.Single(vm.Search.Results);
        vm.Search.Activate(hit);
        Assert.False(vm.Search.IsOpen);
        Assert.Contains("March 2031", vm.RangeTitle, StringComparison.Ordinal);
    }

    [Fact]
    public void Escape_closes_through_overlay_stack()
    {
        var vm = Searchable();
        Assert.True(vm.Search.IsOpen);
        vm.CloseTopOverlay();
        Assert.False(vm.Search.IsOpen);
    }
}
