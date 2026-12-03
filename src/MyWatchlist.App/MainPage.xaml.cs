using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MyWatchlist.App;

public partial class MainPage : ContentPage
{
	public MainPage()
	{
		InitializeComponent();
#if ANDROID
		// BlazorWebView registers its own back handler (it steps back through the WebView's history, e.g.
		// from Watchlist to the page opened before it). Ours is registered after it, so Android asks ours first.
		blazorWebView.BlazorWebViewInitialized += (_, _) => RegisterBackHandler();
#endif
	}

	// System back button, in order: close an open detail sheet or person view, leave a sub-page for its
	// parent tab, return to Discover from the other tabs, and only on Discover leave the app.
	private async Task HandleBackAsync()
	{
		var handled = false;
		try
		{
			// TryDispatchAsync takes a plain Action: run the async part ourselves and wait for its answer.
			var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			if (await blazorWebView.TryDispatchAsync(sp => _ = HandleBackInBlazorAsync(sp, done)))
				handled = await done.Task;
		}
		catch (Exception) { }

		if (!handled)
			LeaveApp();
	}

	private static async Task HandleBackInBlazorAsync(IServiceProvider sp, TaskCompletionSource<bool> done)
	{
		try
		{
			bool closed;
			try { closed = await sp.GetRequiredService<IJSRuntime>().InvokeAsync<bool>("mwHandleBack"); }
			catch (JSException) { closed = false; }
			if (closed)
			{
				done.TrySetResult(true);
				return;
			}

			var nav = sp.GetRequiredService<NavigationManager>();
			var path = "/" + nav.ToBaseRelativePath(nav.Uri).Split('?', '#')[0].Trim('/');
			var target = path switch
			{
				"/" => null,
				"/settings" => "/status",
				_ => "/",
			};
			if (target is not null) nav.NavigateTo(target, replace: true);
			done.TrySetResult(target is not null);
		}
		catch (Exception)
		{
			done.TrySetResult(false);
		}
	}

	private static void LeaveApp()
	{
#if ANDROID
		// Same as Android's default for the root screen: send the app to the background.
		Platform.CurrentActivity?.MoveTaskToBack(true);
#endif
	}

#if ANDROID
	private bool _backHandlerRegistered;

	private void RegisterBackHandler()
	{
		if (_backHandlerRegistered || Platform.CurrentActivity is not AndroidX.Activity.ComponentActivity activity) return;
		activity.OnBackPressedDispatcher.AddCallback(activity, new BackCallback(this));
		_backHandlerRegistered = true;
	}

	private sealed class BackCallback(MainPage page) : AndroidX.Activity.OnBackPressedCallback(true)
	{
		public override void HandleOnBackPressed() => _ = page.HandleBackAsync();
	}
#endif
}
