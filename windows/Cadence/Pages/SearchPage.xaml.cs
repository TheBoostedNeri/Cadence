using Cadence.Core.Config;
using Cadence.Core.Models;
using Cadence.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Cadence.Pages;

public sealed partial class SearchPage : Page
{
    private IReadOnlyList<Track> _results = [];
    private CancellationTokenSource? _search;
    private string _lastQuery = "";

    public SearchPage()
    {
        InitializeComponent();
        ErrorBar.IsOpen = false;
        Loaded += (_, _) => QueryBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Searches once typing pauses, so a query costs one YouTube search per pause.</summary>
    private async void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search?.Cancel();
        var search = _search = new CancellationTokenSource();
        try
        {
            await Task.Delay(SearchPolicy.TypingPause, search.Token);
            await SearchAsync(QueryBox.Text, search.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void QueryBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _search?.Cancel();
        var search = _search = new CancellationTokenSource();
        _lastQuery = "";
        try { await SearchAsync(QueryBox.Text, search.Token); }
        catch (OperationCanceledException) { }
    }

    private async Task SearchAsync(string text, CancellationToken cancellation)
    {
        var query = text.Trim();
        if (query.Length < SearchPolicy.MinimumQueryLength)
        {
            _lastQuery = "";
            Show([]);
            return;
        }
        if (query == _lastQuery) return;
        _lastQuery = query;
        ErrorBar.IsOpen = false;
        LoadingRing.IsActive = true;
        try
        {
            var results = await AppServices.YouTube.SearchAsync(query, cancellation);
            cancellation.ThrowIfCancellationRequested();
            Show(results);
        }
        catch (AppError error)
        {
            _lastQuery = "";
            Show([]);
            ErrorBar.Title = error.Title;
            ErrorBar.Message = error.Message;
            ErrorBar.IsOpen = true;
        }
        finally
        {
            if (!cancellation.IsCancellationRequested) LoadingRing.IsActive = false;
        }
    }

    private void Show(IReadOnlyList<Track> results)
    {
        _results = results;
        Results.ItemsSource = results;
        EmptyState.Visibility = results.Count == 0 && QueryBox.Text.Trim().Length < SearchPolicy.MinimumQueryLength
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void Results_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Track track) AppServices.Player.Play(_results, _results.ToList().IndexOf(track));
    }
}
