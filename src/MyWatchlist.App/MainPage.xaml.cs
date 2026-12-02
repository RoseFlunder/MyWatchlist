using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MyWatchlist.App;

public partial class MainPage : ContentPage
{
	public MainPage()
	{
		InitializeComponent();
	}

	// System back button, in order: close an open detail sheet, leave a sub-page for its parent tab,
	// return to Discover from the other tabs, and only on Discover leave the app.
	protected override bool OnBackButtonPressed()
	{
		_ = HandleBackAsync();
		return true;
	}

	private async Task HandleBackAsync()
	{
		var handled = false;
		try
		{
			await blazorWebView.TryDispatchAsync(async sp =>
			{
				bool closed;
				try { closed = await sp.GetRequiredService<IJSRuntime>().InvokeAsync<bool>("mwHandleBack"); }
				catch (JSException) { closed = false; }
				if (closed)
				{
					handled = true;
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
				if (target is null) return;
				nav.NavigateTo(target, replace: true);
				handled = true;
			});
		}
		catch (Exception) { }

		if (!handled)
			LeaveApp();
	}

	private static void LeaveApp()
	{
#if ANDROID
		// Same as Android's default for the root screen: send the app to the background.
		Platform.CurrentActivity?.MoveTaskToBack(true);
#endif
	}
}
