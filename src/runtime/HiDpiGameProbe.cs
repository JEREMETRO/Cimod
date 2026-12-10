using System;
using System.IO;
using System.Reflection;
using UnityEngine;

// Test-only observer; compiled separately and never merged into product helpers.
public static class HiDpiGameProbe {
    static readonly string Root = Path.GetFullPath(Path.GetDirectoryName(typeof(HiDpiGameProbe).Assembly.Location) + "/../../");
    static readonly BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static DateTime boot = DateTime.UtcNow, last = DateTime.MinValue;
    static DateTime menuDumpDue=DateTime.MaxValue;
    static DateTime nextOfflineCheck=DateTime.MinValue;
    static bool offlineMenu;
    static bool requested, dumped, gameDumped;
    static Assembly game;
    public static string Alias(string path) {
        return path==":273831404:Eixeia1.1" ? Root+"profile/Maps/FixtureEixeia.map" : path;
    }
    public static object PropertyValue(PropertyInfo property,object target,object[] index) {
        if(property!=null && property.Name=="persistentDataPath" && property.DeclaringType.FullName=="UnityEngine.Application")
            return Root+"profile";
        return property.GetValue(target,index);
    }
    static void Log(string text) { File.AppendAllText(Root + "hidpi-probe.log", DateTime.UtcNow.ToString("o") + " " + text + "\n"); }
    static object Field(object obj, string name) {
        if (obj == null) return null;
        for (Type t = obj.GetType(); t != null; t = t.BaseType) {
            FieldInfo f = t.GetField(name, F); if (f != null) return f.GetValue(obj);
        }
        return null;
    }
    static string Hierarchy(Transform t) { string s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
    static void Dump() {
        Log("SCREEN " + Screen.width + "x" + Screen.height + " current="+Screen.currentResolution+" full=" + Screen.fullScreen + " dpi=" + Screen.dpi);
        foreach (string name in new string[] { "UIRoot", "UIOrthoCamera", "UICamera", "UIFont" }) {
            Type type = game.GetType(name); if (type == null) continue;
            foreach (UnityEngine.Object o in Resources.FindObjectsOfTypeAll(type)) {
                Component c = (Component)o;
                Log(name + " " + Hierarchy(c.transform) + " scale=" + c.transform.localScale + " lossy=" + c.transform.lossyScale + " auto=" + Field(o, "automatic") + " manual=" + Field(o, "manualHeight"));
                if (name == "UIFont") {
                    UIFont uf=(UIFont)o;BMFont bm=uf.bmFont;
                    Log("FONT " + c.name + " size=" + uf.size + " baseline="+bm.baseOffset);
                    foreach(char ch in new char[]{'中','M','0','1','-'}) { BMGlyph g=bm.GetGlyph(ch);if(g!=null)Log("BM_METRIC "+c.name+" "+((int)ch).ToString("X4")+" advance="+g.advance+" ink="+g.width+"x"+g.height+" offset="+g.offsetX+","+g.offsetY); }
                }
            }
        }
        foreach (Camera c in Camera.allCameras) Log("CAM " + Hierarchy(c.transform) + " ortho=" + c.orthographic + " size=" + c.orthographicSize + " mask=" + c.cullingMask);
        int count=0;
        foreach (UnityEngine.Object o in Resources.FindObjectsOfTypeAll(game.GetType("UILabel"))) {
            Component c=(Component)o;
            if (!c.gameObject.activeInHierarchy) continue;
            if (++count>12) break;
            object font=Field(o,"mFont");
            Material mat=Field(o,"mMat") as Material;
            object geom=Field(o,"mGeom");object cols=Field(geom,"cols");object uvs=Field(geom,"uvs");
            Array cb=Field(cols,"buffer") as Array,ub=Field(uvs,"buffer") as Array;
            Log("LABEL "+Hierarchy(c.transform)+" text="+Field(o,"mText")+" scale="+c.transform.localScale+" font="+(font==null?"null":((UnityEngine.Object)font).name)+" color="+Field(o,"mColor")+" mat="+(mat==null?"null":mat.name+" shader="+mat.shader.name+" tex="+mat.mainTexture)+" firstColor="+(cb==null?"null":cb.GetValue(0).ToString())+" firstUV="+(ub==null?"null":ub.GetValue(0).ToString()));
        }
        foreach (Font f in Resources.FindObjectsOfTypeAll(typeof(Font))) {
            Texture texture=f.material==null?null:f.material.mainTexture;
            Log("DYNAMIC_FONT "+f.name+" families="+String.Join(",",f.fontNames)+" texture="+(texture==null?"null":texture.width+"x"+texture.height));
        }
        int rays=0,hits=0;
        MethodInfo raycast=game.GetType("UICamera").GetMethod("Raycast",F);
        foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(game.GetType("UICamera"))) {
            Component ui=(Component)o; Camera cam=ui.GetComponent<Camera>(); if(cam==null)continue;
            foreach (BoxCollider collider in UnityEngine.Object.FindObjectsOfType(typeof(BoxCollider))) {
                if (collider.gameObject.layer!=ui.gameObject.layer || !collider.enabled)continue;
                Vector3 p=cam.WorldToScreenPoint(collider.bounds.center);
                if(p.x<0 || p.x>Screen.width || p.y<0 || p.y>Screen.height)continue;
                object[] args=new object[]{p,new RaycastHit()}; rays++;
                if((bool)raycast.Invoke(null,args) && ((RaycastHit)args[1]).collider==collider)hits++;
            }
        }
        Log("UI_RAYCAST candidates="+rays+" exact_hits="+hits);
        Type helper = game.GetType("CIM2HiDpiV1");
        if (helper != null) {
            foreach(UnityEngine.Object obj in Resources.FindObjectsOfTypeAll(game.GetType("UIWidget"))) {
                UIWidget widget=obj as UIWidget;if(widget==null || !widget.gameObject.activeInHierarchy)continue;
                string path=Hierarchy(widget.transform);if(path.IndexOf("Tooltip",StringComparison.OrdinalIgnoreCase)<0)continue;
                Material mat=widget.material;UILabel label=widget as UILabel;
                Log("TIP_WIDGET "+path+" type="+widget.GetType().Name+" visible="+widget.visibleFlag+" depth="+widget.depth+" material="+(mat==null?"NULL":mat.GetInstanceID()+":"+mat.name+" shader="+(mat.shader==null?"NULL":mat.shader.name)+" tex="+mat.mainTexture)+" fontMaterial="+(label==null||label.font==null?"none":label.font.material.ToString())+" text="+(label==null?"":label.processedText));
            }
            Texture2D atlas=helper.GetField("HiDpiGlyphTexture",F).GetValue(null) as Texture2D;
            if(atlas!=null)File.WriteAllBytes(Root+"gdi-atlas.png",atlas.EncodeToPNG());
            foreach(UnityEngine.Object draw in Resources.FindObjectsOfTypeAll(game.GetType("UIDrawCall"))) {
                Component dc=(Component)draw; Renderer renderer=Field(draw,"mRen") as Renderer;
                if(renderer==null)continue;
                foreach(Material mat in renderer.sharedMaterials)if(mat!=null)Log("DRAWMAT "+Hierarchy(dc.transform)+" name="+mat.name+" shader="+mat.shader.name+" queue="+mat.renderQueue+" order="+renderer.sortingOrder+" tex="+mat.mainTexture+" offset="+mat.mainTextureOffset+" scale="+mat.mainTextureScale+" bounds="+renderer.bounds+" color="+(mat.HasProperty("_Color")?mat.color.ToString():"none"));
            }
            Log("SCALE " + helper.GetMethod("Scale").Invoke(null, null) + " source=" + helper.GetMethod("MonitorSource").Invoke(null,null));
            Log("AUTO_SCALE "+helper.GetMethod("DetectScale").Invoke(null,new object[]{Screen.width,Screen.height,Screen.fullScreen})+" source="+helper.GetMethod("MonitorSource").Invoke(null,null));
            MethodInfo status=helper.GetMethod("FontStatus");if(status!=null)Log("FONT_STATUS "+status.Invoke(null,null));
            MethodInfo samples=helper.GetMethod("GlyphSamples");if(samples!=null)Log("GLYPH_SAMPLES "+samples.Invoke(null,null));
        }
    }
    public static void Menu(object menu) {
        try {
            game = menu.GetType().Assembly; Application.runInBackground = true;
            if (!requested) { requested = true; Screen.SetResolution(3840,2160,true); Log("RESOLUTION_REQUEST 3840x2160 fullscreen"); }
            if (!dumped && (DateTime.UtcNow - boot).TotalSeconds > 12) { dumped = true; Dump(); }
            if (File.Exists(Root + "ui.request") && Field(menu,"m_mainMenu")!=null && (DateTime.UtcNow-boot).TotalSeconds>20) {
                File.Delete(Root+"ui.request");
                offlineMenu=true;
                // Local UI fixture only: display the native menu despite an unavailable Steam client.
                menu.GetType().GetField("m_quitOnFail",F).SetValue(menu,false);
                Screen.SetResolution(3840,2160,true);
                menu.GetType().GetMethod("SetPage",F).Invoke(menu,new object[]{"main"});
                menu.GetType().GetField("m_quitOnFail",F).SetValue(menu,false);
                object dialog=Field(menu,"m_errorDialog");
                if (dialog is Component) ((Component)dialog).gameObject.SetActive(false);
                if (dialog is GameObject) ((GameObject)dialog).SetActive(false);
                Log("OFFLINE_MENU_FIXTURE");menuDumpDue=DateTime.UtcNow.AddSeconds(2);
            }
            if(offlineMenu && DateTime.UtcNow>=nextOfflineCheck)
            {
                nextOfflineCheck=DateTime.UtcNow.AddSeconds(1);
                Type errors=game.GetType("ErrorDialog");
                if(errors!=null)foreach(UnityEngine.Object error in Resources.FindObjectsOfTypeAll(errors))
                {
                    Component dialog=error as Component;
                    if(dialog!=null && dialog.gameObject.activeInHierarchy && Hierarchy(dialog.transform).StartsWith("MainMenuUI/"))dialog.gameObject.SetActive(false);
                }
            }
            if(DateTime.UtcNow>=menuDumpDue){menuDumpDue=DateTime.MaxValue;Dump();}
            if(File.Exists(Root+"dump.request")){File.Delete(Root+"dump.request");Dump();}
            if (File.Exists(Root + "load.request")) {
                File.Delete(Root + "load.request");
                menu.GetType().GetMethod("OnLoadGame",F).Invoke(menu,new object[]{Root+"profile/Saves/TestCity.save"});
                Log("LOAD_REQUEST");
            }
        } catch (Exception e) { if ((DateTime.UtcNow-last).TotalSeconds > 10) { last=DateTime.UtcNow; Log("ERROR "+e); } }
    }
    public static void Tick(object state) {
        try {
            game = state.GetType().Assembly;
            if(File.Exists(Root+"4k.request")){File.Delete(Root+"4k.request");Screen.SetResolution(3840,2160,true);Log("RESOLUTION_REQUEST 3840x2160 city");}
            if ((DateTime.UtcNow-last).TotalSeconds < 5) return;
            last=DateTime.UtcNow; Log("TICK " + Field(state,"m_simulationTime") + " loading=" + game.GetType("SessionData").GetField("m_loadingState").GetValue(null));
            if (Field(state,"m_gameStarted") is bool && (bool)Field(state,"m_gameStarted")) {
                if (!gameDumped) { gameDumped=true; Dump(); }
                if (File.Exists(Root+"dump.request")) { File.Delete(Root+"dump.request"); Dump(); }
                Type helper=game.GetType("CIM2HiDpiV1");
                if(helper!=null && helper.GetMethod("FontStatus")!=null)Log("FONT_STATUS "+helper.GetMethod("FontStatus").Invoke(null,null));
            }
        } catch (Exception e) { Log("TICK_ERROR "+e); }
    }
}
