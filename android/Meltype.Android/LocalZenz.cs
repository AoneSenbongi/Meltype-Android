// SPDX-License-Identifier: GPL-3.0-or-later
using Android.Content;
using Meltype.AndroidCore;

namespace Meltype.Mobile;

internal static class LocalZenz
{
    private const string Model = "zenz-v3.2-small-Q5_K_M.gguf";
    private const string NazunaModel = "nazuna-small-q8_0.gguf";
    private const string NazunaHash = "51C2EF57D1859D4A6C940B0C213C0C992E1E14D0C63CD18BF14C752D4C66A50C";
    private static string ModelPath(Context context, string folder, string name) => Path.Combine(context.FilesDir!.AbsolutePath, folder, name);
    public static bool NazunaAvailable(Context context) => Available(context, "nazuna", NazunaModel);
    public static NativeZenzEvaluator CreateNazuna(Context context) => Create(context, "nazuna", NazunaModel, NazunaHash);
    public static bool Available(Context context) => Available(context, "zenz", Model);
    private static bool Available(Context context, string folder, string name)
    {
        try { return File.Exists(ModelPath(context, folder, name)) || context.Assets!.List(folder)?.Contains(name) == true; }
        catch (Java.IO.IOException) { return false; }
    }
    public static NativeZenzEvaluator Create(Context context) => Create(context, "zenz", Model, NativeZenzEvaluator.ModelSha256);
    private static NativeZenzEvaluator Create(Context context, string folder, string name, string hash)
    {
        var app = context.ApplicationContext!;
        var path = ModelPath(app, folder, name);
        return new NativeZenzEvaluator(path, () =>
        {
            if (File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var source = app.Assets!.Open(folder + "/" + name))
                using (var target = File.Create(temporary)) source.CopyTo(target);
                File.Move(temporary, path, overwrite: true);
            }
            catch (Java.IO.IOException error) { throw new IOException("Local model asset is unavailable", error); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }, hash);
    }
}
