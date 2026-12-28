using Microsoft.Extensions.Logging;

namespace Litra.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
#if ANDROID
		// I campi hanno già un bordo arrotondato. Evita la seconda linea di Android.
		Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("LitraField", (handler, _) =>
			handler.PlatformView.BackgroundTintList =
				Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
		Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("LitraChoice", (handler, _) =>
			handler.PlatformView.BackgroundTintList =
				Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
#endif
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
