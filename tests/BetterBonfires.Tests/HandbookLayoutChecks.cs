using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using BetterBonfires;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

// The server test resolves the real collectibles. Here we give the native
// rich-text renderer lightweight stacks and measure the resulting layout
// without an OpenGL window or a running client.
internal static class HandbookLayoutChecks
{
    public class Proxy : DispatchProxy
    {
        System.Func<string,object?[]?,object?> call=null!;
        protected override object? Invoke(MethodInfo? method,object?[]? args) => call(method!.Name,args);
        public static T For<T>(System.Func<string,object?[]?,object?> fn) where T:class
        {
            var proxy=Create<T,Proxy>();
            ((Proxy)(object)proxy).call=fn;
            return proxy;
        }
    }

    static void CheckDialogLabels(ICoreClientAPI api,JsonElement lang,float scale)
    {
        string L(string key)=>lang.GetProperty(key).GetString()!;
        var detail=CairoFont.WhiteDetailText().WithFontSize(14);
        void Fits(CairoFont font,string text,int width)
        {
            var m=font.GetTextExtents(text);
            if(Math.Max(m.Width,m.XAdvance) > width*scale)
                throw new InvalidDataException($"Dialog '{text}' needs {Math.Ceiling(m.XAdvance/scale)} px, has {width} at {scale}x");
        }
        foreach(var key in new[]{"input-label","result-label","needs-vessel","add-ingredients","spit-label"})
            Fits(detail,L(key),HearthGrid.Width);
        foreach(var key in new[]{"phase-lit","phase-cold","phase-embers"})
            Fits(detail,L("fuel-label")+" · "+L(key),HearthGrid.Width);
        {
            const int size=34,w=56,h=58;
            var sample=$"<font size=\"{size}\"><itemstack type=\"block\">betterbonfires:bonfire-hearth-cold</itemstack></font>";
            var parts=VtmlUtil.Richtextify(api,sample,CairoFont.WhiteSmallText());
            using var image=new GuiElementRichtext(api,parts,ElementBounds.Fixed(0,0,w,h).WithEmptyParent());
            image.CalcHeightAndPositions();
            var icon=parts.OfType<SlideshowItemstackTextComponent>().Single();
            if(icon.BoundsPerLine.Any(b=>b.X+b.Width>w*scale+1 || b.Y+b.Height>h*scale+1))
                throw new InvalidDataException($"Fire icon exceeds {w} x {h} at scale {scale}");
        }
        Fits(detail,L("rack-label")+" 14/14",86);
        Fits(detail,L("done"),52);
        Fits(detail,"99%",52);
        Fits(detail,L("ash-label"),64);
        string stoneHint=string.Format(L("edging"),28,28,20,25,50)+" · "+string.Format(L("warmth"),50);
        foreach (var line in stoneHint.Split('\n'))
            Fits(CairoFont.WhiteDetailText().WithFontSize(14),line,HearthGrid.Width-4);
        Fits(detail,"999°C",52);
        Fits(CairoFont.WhiteSmallText().WithFontSize(18),"2000 °C",85);
        var icons=new IconUtil(api);
        const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
        var nativeType=typeof(GuiDialogBlockEntityFirepit);
        var native=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(nativeType);
        typeof(GuiDialog).GetField("capi",hidden)!.SetValue(native,api);
        var data=new TreeAttribute();
        typeof(GuiDialogGeneric).GetProperty("Attributes")!.SetValue(native,data);
        nativeType.GetField("cookingSlotsSlotBounds",hidden)!.SetValue(native,ElementBounds.Fixed(0,0,0,0));
        foreach (float fraction in new[]{0f,.18f,.5f,1f})
        {
            using var expected=new Cairo.ImageSurface(Cairo.Format.Argb32,(int)(206*scale),(int)(108*scale));
            using var actual=new Cairo.ImageSurface(Cairo.Format.Argb32,expected.Width,expected.Height);
            using var ctx=new Cairo.Context(actual);
            using var stock=new Cairo.Context(expected);
            data.SetFloat("fuelBurnTime",fraction);
            data.SetFloat("oreCookingTime",fraction);
            nativeType.GetMethod("OnBgDraw",hidden)!.Invoke(native,[stock,expected,null]);
            CookingDialog.DrawFlame(ctx,icons,fraction);
            CookingDialog.DrawArrow(ctx,icons,fraction);
            actual.Flush();
            expected.Flush();
            if (!actual.Data.SequenceEqual(expected.Data))
                throw new InvalidDataException($"Native firepit icons differ at {scale}x, fill {fraction}");
        }
        foreach (bool flame in new[]{true,false})
        {
            int prior=-1;
            foreach (float fraction in new[]{0f,.5f,1f})
            {
                using var surface=new Cairo.ImageSurface(Cairo.Format.Argb32,(int)(206*scale),(int)(108*scale));
                using var ctx=new Cairo.Context(surface);
                if (flame) CookingDialog.DrawFlame(ctx,icons,fraction);
                else CookingDialog.DrawArrow(ctx,icons,fraction);
                surface.Flush();
                var pixels=surface.Data;
                int filled=0,outline=0;
                for(int n=0;n<pixels.Length;n+=4)
                {
                    if (pixels[n+3]>100) outline++;
                    if (pixels[n+(flame?2:1)]>80) filled++;
                }
                if(outline==0 || filled<=prior || fraction==0 && filled!=0)
                    throw new InvalidDataException($"Invalid {(flame?"flame":"arrow")} at {fraction}, {scale}x");
                prior=filled;
            }
        }
        int width=(int)(5*(GuiElementPassiveItemSlot.unscaledSlotSize+GuiElementItemSlotGridBase.unscaledSlotPadding))-4;
        foreach(var design in BetterBonfires.Core.Design.All.Values.Where(d=>d.Ash==null))
        {
            string name=L($"block-bonfire-{design.Id}-cold");
            string cost=string.Format(L("cost"),1+2*design.RadiusX,1+2*design.RadiusZ,design.BuildCost);
            Fits(detail,name,width);
            Fits(detail,cost,width);
        }
        foreach(var key in new[]{"plan-auto","plan-vanilla","ring-name","auto-cost","vanilla-cost","ring-cost"})
            Fits(detail,L(key),width);
        if(lang.TryGetProperty("rotate",out _) || lang.TryGetProperty("direction",out _))
            throw new InvalidDataException("Unexpected rotation controls");
    }

    public static void Run(string game, ILogger log, List<string> pages, JsonElement en, JsonElement zh)
    {
        var cairo=Path.Combine(game,"Lib","libcairo-2.dll");
        if (!OperatingSystem.IsWindows() || !File.Exists(cairo)) return;
        NativeLibrary.SetDllImportResolver(typeof(Cairo.Context).Assembly,(name,_,_)=>
            name.Contains("cairo",StringComparison.OrdinalIgnoreCase)?NativeLibrary.Load(cairo):IntPtr.Zero);
        var registry=Proxy.For<IClassRegistryAPI>((m,_)=>m=="CreateInvNetworkUtil"?null:throw new Exception(m));
        var world=Proxy.For<IClientWorldAccessor>((m,args)=>m switch
        {
            "GetBlock"=>new Block { Code=(AssetLocation)args![0]! },
            "GetItem"=>new Item { Code=(AssetLocation)args![0]! },
            _=>throw new Exception(m)
        });
        var keys=new Vintagestory.API.Datastructures.OrderedDictionary<string,HotKey>();
        void Bind(string code,GlKeys key) => keys[code]=new HotKey {Code=code,CurrentMapping=new KeyCombination{KeyCode=(int)key}};
        var input=Proxy.For<IInputAPI>((m,_)=>m=="get_HotKeys"?keys:throw new Exception(m));
        var draw=new TextDrawUtil();
        IconUtil? nativeIcons=null;
        var gui=Proxy.For<IGuiAPI>((m,_)=>m switch {
            "get_Text"=>draw,"get_Icons"=>nativeIcons, "LoadOrUpdateCairoTexture"=>null, _=>throw new Exception(m)});
        var api=Proxy.For<ICoreClientAPI>((m,_)=>m switch
        {
            "get_Logger"=>log, "get_World"=>world, "get_ClassRegistry"=>registry,"get_Input"=>input,"get_Gui"=>gui,
            _=>throw new Exception(m)
        });
        nativeIcons=new IconUtil(api);
        if (Environment.GetEnvironmentVariable("COOKUI_DLL") is { Length:>0 } cookUi)
        {
            var assembly=Assembly.LoadFrom(cookUi);
            var system=(ModSystem)Activator.CreateInstance(assembly.GetType("CookUi.CookUiModSystem",true)!)!;
            var station=CookUiCompat.Register(api,system);
            var contract=assembly.GetType("CookUi.ICookingStation",true)!;
            var pot=new ItemStack(new BlockCookingContainer { Code=new AssetLocation("game:claypot-red-fired") });
            ItemSlot[] slots=[new DummySlot(),new DummySlot(),new DummySlot(),new DummySlot()];
            var contents=station.Contents(pot,slots);
            if (contract.GetProperty("Id")!.GetValue(station) as string!="betterbonfires:bonfire" ||
                contract.GetMethod("GetContents")!.Invoke(station,[null])!=null ||
                contents.GetType().GetProperty("Container")!.GetValue(contents)!=pot ||
                contents.GetType().GetProperty("Slots")!.GetValue(contents)!=slots)
                throw new InvalidDataException("Cook UI station data mismatch");
            var choice=new PotSelection();
            if (choice.Read(station,(pot,slots),0)!=null || choice.Read(station,(pot,slots),1000)!=null)
                throw new InvalidDataException("Empty pot would open Cook UI");
            slots[1].Itemstack=new ItemStack(new Item());
            if (choice.Read(station,(pot,slots),1200)!=null || choice.Read(station,(pot,slots),1399)!=null ||
                choice.Read(station,(pot,slots),1400) is not { } active ||
                choice.Read(station,(pot,slots),1500)!=active || choice.Read(station,(pot,slots.ToArray()),1501)!=null ||
                choice.Read(station,null,1800)!=null)
                throw new InvalidDataException("Cook UI selection debounce");
            Console.WriteLine("Cook UI registration, recipe source and four live slots passed.");
        }
        int count=0;
        var savedScale=RuntimeEnv.GUIScale;
        var savedLocale=Lang.CurrentLocale;
        foreach(var (locale,lang) in new[]{("en",en),("zh-cn",zh)})
        {
            Lang.AvailableLanguages.TryGetValue(locale,out var savedLanguage);
            Lang.AvailableLanguages[locale]=new TranslationService(locale,log,null!,
                locale=="en"?EnumLinebreakBehavior.AfterWord:EnumLinebreakBehavior.AfterCharacter);
            Lang.AvailableLanguages[locale].PreLoad(Path.Combine(game,"assets"));
            Lang.ChangeLanguage(locale);
            if (locale=="en") DialogChecks.Run(log,game);
            foreach(float scale in new[]{1f,1.125f,1.5f,2f})
            foreach(int width in new[]{360,550})
            foreach(var key in pages)
            {
                RuntimeEnv.GUIScale=scale;
                var text=lang.GetProperty(key).GetString()!;
                Bind("shift",width==360 ? GlKeys.LShift : GlKeys.Keypad7);
                Bind("ctrl",width==360 ? GlKeys.LControl : GlKeys.Keypad2);
                Bind("secondarymouse",width==360 ? (GlKeys)242 : GlKeys.Keypad9);
                var font=CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2);
                var components=VtmlUtil.Richtextify(api,text,font);
                var expected=System.Text.RegularExpressions.Regex.Matches(text,"<hk>([^<]+)</hk>")
                    .Select(hit=>keys[hit.Groups[1].Value.Replace("rightmouse","secondarymouse")].CurrentMapping.ToString());
                if (!components.OfType<HotkeyComponent>().Select(c=>c.DisplayText).SequenceEqual(expected))
                    throw new InvalidDataException("Handbook hotkey bindings differ");
                using var rich=new GuiElementRichtext(api,components,ElementBounds.Fixed(0,0,width,100).WithEmptyParent());
                rich.CalcHeightAndPositions();
                var spans=components.OfType<RichTextComponent>().ToArray();
                if(!spans.Any(c=>c.Font.Slant==Cairo.FontSlant.Italic) ||
                    spans.Select(c=>VtmlUtil.toHexColor(c.Font.Color)).Distinct().Count()<4)
                    throw new InvalidDataException("Expected italic and coloured guide spans");
                if(width==360) CheckDialogLabels(api,lang,scale);
                var icons=components.OfType<SlideshowItemstackTextComponent>().ToArray();
                string context=$"{locale} {key}, width {width}, scale {scale}";
                if(icons.Length!=text.Split("<itemstack ").Length-1 ||
                    components.OfType<LinkTextComponent>().Count()!=text.Split("<a ").Length-1)
                    throw new InvalidDataException("Missing handbook icons or links: "+context);
                if(!double.IsFinite(rich.Bounds.fixedHeight) || rich.Bounds.fixedHeight<=0 ||
                   icons.Any(i=>i.Itemstacks.Length!=1 || !i.ShowTooltip || i.BoundsPerLine.Any(b=>
                       b.Width<=0 || b.Height<=0 || b.X<0 || b.X+b.Width>width*scale+2)))
                    throw new InvalidDataException("Invalid handbook layout: "+context);
                var clipped=components.OfType<RichTextComponent>().SelectMany(c=>c.Lines)
                    .FirstOrDefault(l=>!string.IsNullOrWhiteSpace(l.Text) && l.Bounds.X+l.Bounds.Width>width*scale+2);
                if(clipped!=null)throw new InvalidDataException($"Clipped handbook text: {context} '{clipped.Text}'");
                count++;
            }
            if(savedLanguage==null)Lang.AvailableLanguages.Remove(locale);
            else Lang.AvailableLanguages[locale]=savedLanguage;
        }
        Lang.ChangeLanguage(savedLocale);
        RuntimeEnv.GUIScale=savedScale;
        Console.WriteLine($"Native handbook: {count} Cairo layouts with inline stacks and links. Firepit pixels match at 4 scales and 4 fill levels.");
    }
}
