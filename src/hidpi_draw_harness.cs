using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

internal static class HiDpiDrawHarness
{
    private static int checks;
    private static void Check(string name,bool ok){checks++;if(!ok)throw new Exception(name);}
    private static void Invoke(string name,params object[] args){typeof(CIM2HiDpiV1).GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,args);}
    private static BetterList<Vector3> V(float x,float y)
    {BetterList<Vector3> a=new BetterList<Vector3>();a.Add(new Vector3(x+8,y,0));a.Add(new Vector3(x+8,y-10,0));a.Add(new Vector3(x,y-10,0));a.Add(new Vector3(x,y,0));return a;}
    private static BetterList<Vector2> U(){BetterList<Vector2> a=new BetterList<Vector2>();for(int i=0;i<4;i++)a.Add(new Vector2(.1f,.2f));return a;}
    private static BetterList<Color> C(){BetterList<Color> a=new BetterList<Color>();for(int i=0;i<4;i++)a.Add(new Color(.2f,.3f,.4f,.5f));return a;}
    private static void Begin(UILabel label,bool hud){Invoke("FontDrawObserve",label,CIM2HiDpiV1.camera,new Vector3(0,0,0));Invoke("FontDrawBegin",label,hud);}
    private static void Remember(UILabel l,char ch,Vector3 old,Rect allowed){Invoke("FontDrawRemember",l,ch,24,0,old,allowed);}
    private static void Draw(UILabel l,BetterList<Vector3> v,BetterList<Vector2> u,BetterList<Color> c){Invoke("FontDrawLabel",l,v,u,c);}
    private static bool Fill(UILabel label,char ch,Rect allowed)
    {
        BetterList<Vector3> vertices=V(10,80);BetterList<Vector2> uvs=U();
        Begin(label,false);Remember(label,ch,vertices.buffer[3],allowed);Draw(label,vertices,uvs,C());
        return uvs.buffer[0].x!=.1f;
    }
    private static void LineBoundsCase(float gap,bool complete,char first='K',char second='O')
    {
        UILabel label=new UILabel();Begin(label,false);
        BetterList<Vector3> v=V(10,80);
        BetterList<Vector2> u=U();BetterList<Color> c=C();
        for(int row=0;row<2;row++)
        {
            BetterList<Vector3> extra=row==0 ? V(18+gap,80) : V(12,55);
            for(int j=0;j<4;j++){v.Add(extra.buffer[j]);u.Add(u.buffer[j]);c.Add(c.buffer[j]);}
        }
        Rect placeholder=new Rect(0,0,1,1);
        for(int k=0;k<v.size;k+=4)
            Invoke("FontDrawRemember",label,k==0?first:k==4?second:'S',24,k,v.buffer[k+3],placeholder);
        for(int i=0;i<v.size;i++){Vector3 p=v.buffer[i];p.x+=5;v.buffer[i]=p;}
        Invoke("FontDrawLineBounds",label,v,0,8,new Rect(13,64,30,18));
        Invoke("FontDrawLineBounds",label,v,8,12,new Rect(14,39,20,18));
        CIM2HiDpiV1.FontDrawUse run=(CIM2HiDpiV1.FontDrawUse)CIM2HiDpiV1.HiDpiDrawLabels[label];
        CIM2HiDpiV1.FontDrawRecord a=(CIM2HiDpiV1.FontDrawRecord)run.glyphs[0];
        CIM2HiDpiV1.FontDrawRecord b=(CIM2HiDpiV1.FontDrawRecord)run.glyphs[1];
        CIM2HiDpiV1.FontDrawRecord d=(CIM2HiDpiV1.FontDrawRecord)run.glyphs[2];
        Check("aligned anchors",a.oldLeftTop.x==15 && Math.Abs(b.oldLeftTop.x-(23+gap))<.0001f);
        Check("row edges and shared midpoint",a.allowed.x==13 && Math.Abs(a.allowed.x+a.allowed.width-(23+gap/2))<.0001f &&
            Math.Abs(b.allowed.x-(23+gap/2))<.0001f && b.allowed.x+b.allowed.width==43);
        Check("next row isolated",a.allowed.y==64 && d.allowed.x==14 && d.allowed.y==39 && d.allowed.height==18);
        int rejects=CIM2HiDpiV1.HiDpiDrawBoundsRejects,ok=CIM2HiDpiV1.HiDpiDrawLabelsComplete,failed=CIM2HiDpiV1.HiDpiDrawLabelsFallback;
        Draw(label,v,u,c);
        for(int i=0;i<u.size;i+=4)Check("all quads use expected provider",(u.buffer[i].x!=.1f)==complete);
        Check("one outcome per label",CIM2HiDpiV1.HiDpiDrawBoundsRejects==rejects+(complete?0:1) &&
            CIM2HiDpiV1.HiDpiDrawLabelsComplete==ok+(complete?1:0) && CIM2HiDpiV1.HiDpiDrawLabelsFallback==failed+(complete?0:1));
    }
    private static void ObservedBounds(float minX,float maxX,float left,float right,string name)
    {
        var record=new CIM2HiDpiV1.FontDrawRecord();record.allowed=new Rect(minX,0,maxX-minX,20);
        var allow=typeof(CIM2HiDpiV1).GetMethod("FontDrawAllowed",BindingFlags.Static|BindingFlags.NonPublic);
        object[] args={CIM2HiDpiV1.camera,new Transform(),record,new Vector3(),left,1f,right,19f,0f};
        Check(name+" strict outer row rejects",!(bool)allow.Invoke(null,args));
        record.leftRoom=10;record.rightRoom=10;
        Check(name+" both inner edges use exclusive pixel partitions",(bool)allow.Invoke(null,args));
        record.leftRoom=.01f;
        Check(name+" limited adjacent space cannot cross the parent row",!(bool)allow.Invoke(null,args));
        record.leftRoom=10;args[5]=-.2f;
        Check(name+" vertical row remains strict",!(bool)allow.Invoke(null,args));
    }
    private static void BlankSpaceCase()
    {
        Invoke("FontDrawReset");
        var space=new CIM2HiDpiV1.GlyphBitmap();
        space.width=1;space.height=1;space.alpha=new byte[1];
        var entry=new CIM2HiDpiV1.GlyphAtlasEntry();entry.bitmap=space;
        CIM2HiDpiV1.HiDpiGlyphLookup[(24<<16)|' ']=entry;
        UILabel label=new UILabel();
        for(int step=0;step<2;step++)
        {
            space.alpha[0]=(byte)step;
            BetterList<Vector3> vertices=V(10,80),second=V(30,80);
            BetterList<Vector2> uvs=U();BetterList<Color> colors=C();
            for(int j=0;j<4;j++){vertices.Add(second.buffer[j]);uvs.Add(uvs.buffer[j]);colors.Add(colors.buffer[j]);}
            Begin(label,false);
            Remember(label,'Z',vertices.buffer[3],new Rect(8,60,20,24));
            Invoke("FontDrawRemember",label,' ',24,4,vertices.buffer[7],new Rect(28,60,20,24));
            Draw(label,vertices,uvs,colors);
            Check("transparent source space does not reject visible text, inked space retains guard "+step,
                (uvs.buffer[0].x!=.1f)==(step==0) && uvs.buffer[4].x==.1f);
        }
        space.alpha[0]=0;
        for(int blank=0;blank<2;blank++)
        {
            Begin(label,false);
            var v=V(10,80);
            for(int j=0;j<2;j++){var next=V(18+j*6,80);for(int n=0;n<4;n++)v.Add(next.buffer[n]);}
            var row=new Rect(8,60,35,25);
            Invoke("FontDrawRemember",label,'六',24,0,v.buffer[3],row);
            if(blank==1)Invoke("FontDrawRemember",label,' ',24,4,v.buffer[7],row);
            Invoke("FontDrawRemember",label,'-',24,8,v.buffer[11],row);
            Invoke("FontDrawLineBounds",label,v,0,12,row);
            var use=(CIM2HiDpiV1.FontDrawUse)CIM2HiDpiV1.HiDpiDrawLabels[label];
            var before=(CIM2HiDpiV1.FontDrawRecord)use.glyphs[0];
            var after=(CIM2HiDpiV1.FontDrawRecord)use.glyphs[1];
            Check("only proven transparent quad allows nearest ink pair check",after.previousDevice==(blank==1));
            Check("unknown source quad retains midpoint bound",(before.rightRoom>0)==(blank==1));
        }
        CIM2HiDpiV1.HiDpiGlyphLookup.Remove((24<<16)|' ');
    }
    private static void TransparentBorderCase()
    {
        Invoke("FontDrawReset");
        Rect inkBox=new Rect(10,67,7,12);
        UILabel label=new UILabel();BetterList<Vector3> vertices=V(10,80);BetterList<Vector2> uvs=U();
        Begin(label,false);Remember(label,'\u5cf0',vertices.buffer[3],inkBox);Draw(label,vertices,uvs,C());
        Check("transparent padding alone cannot force a source redraw",uvs.buffer[0].x!=.1f);
        Check("trimmed mask preserves the original device ink coordinates",vertices.buffer[3].x==10 &&
            vertices.buffer[3].y==79 && vertices.buffer[1].x==17 && vertices.buffer[1].y==67);
        CIM2HiDpiV1.GlyphBitmap mask=CIM2HiDpiV1.HiDpiGlyphEntries[CIM2HiDpiV1.HiDpiGlyphEntryCount-1].bitmap;
        Check("every nonzero coverage sample remains unchanged",mask.width==7 && mask.height==12 && mask.alpha.Length==84);
        for(int y=0;y<12;y++)for(int x=0;x<7;x++)
            Check("preserve interior alpha "+x+","+y,mask.alpha[y*7+x]==1+(y+1)*9+x+1);
        Check("empty device result cannot erase an inked source glyph",!Fill(label,'\u5c90',new Rect(0,0,100,100)));
        Check("one faint sample outside the box still rejects the mask",!Fill(label,'\u5ce1',inkBox));
    }
    private static void CachedFallbackCases()
    {
        UILabel label=new UILabel();Rect wide=new Rect(8,60,20,24),narrow=new Rect(10,70,8,10);
        string failures="";int calls;
        Invoke("FontDrawClear");CIM2HiDpiV1.fail=true;calls=CIM2HiDpiV1.rasters;
        for(int i=0;i<8;i++)if(Fill(label,'F',wide))failures+=" failed backend drew;";
        if(CIM2HiDpiV1.rasters!=calls+1)failures+=" repeated backend failure raster;";
        CIM2HiDpiV1.fail=false;
        Invoke("FontDrawClear");calls=CIM2HiDpiV1.rasters;
        for(int i=0;i<8;i++)if(Fill(label,'N',narrow))failures+=" overflow cropped;";
        if(CIM2HiDpiV1.rasters!=calls+1)failures+=" repeated overflow raster;";
        if(!Fill(new UILabel(),'N',wide))failures+=" narrow label poisoned wide label;";
        if(CIM2HiDpiV1.rasters!=calls+1)failures+=" wide label rerasterized cached mask;";
        Invoke("FontDrawClear");calls=CIM2HiDpiV1.rasters;
        CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;
        for(int i=0;i<8;i++)if(Fill(label,'P',wide))failures+=" full atlas drew;";
        if(CIM2HiDpiV1.rasters!=calls+1)failures+=" repeated full-atlas raster;";
        CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;
        Check("fallback raster cache:"+failures,failures.Length==0);
        Invoke("FontDrawClear");
    }
    private static void RasterCacheLifetimeCases()
    {
        UILabel label=new UILabel();Rect wide=new Rect(8,60,20,24);int calls;
        Invoke("FontDrawClear");CIM2HiDpiV1.fail=true;Fill(label,'B',wide);CIM2HiDpiV1.fail=false;
        calls=CIM2HiDpiV1.rasters;
        Check("cached backend failure remains GDI until invalidated",!Fill(label,'B',wide)&&CIM2HiDpiV1.rasters==calls);
        Invoke("FontDrawClear");
        Check("provider clear releases raster entries and bytes",CIM2HiDpiV1.HiDpiDrawRasters.Count==0&&CIM2HiDpiV1.HiDpiDrawRasterBytes==0);
        Check("provider clear retries a previous backend failure",Fill(label,'B',wide)&&CIM2HiDpiV1.rasters==calls+1);
        CIM2HiDpiV1.fail=true;Fill(label,'D',wide);CIM2HiDpiV1.fail=false;calls=CIM2HiDpiV1.rasters;
        Invoke("FontDrawReset");
        Check("atlas reset releases raster entries and bytes",CIM2HiDpiV1.HiDpiDrawRasters.Count==0&&CIM2HiDpiV1.HiDpiDrawRasterBytes==0);
        Check("atlas reset retries a previous backend failure",Fill(label,'D',wide)&&CIM2HiDpiV1.rasters==calls+1);
        Invoke("FontDrawClear");CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;
        Check("unpacked result preserves GDI geometry",!Fill(label,'G',wide));calls=CIM2HiDpiV1.rasters;
        int packFailures=CIM2HiDpiV1.HiDpiDrawPackFailures;
        for(int i=0;i<8;i++)Check("same atlas generation retains packing failure "+i,!Fill(label,'G',wide));
        Check("same atlas generation avoids raster and pack retries",CIM2HiDpiV1.rasters==calls&&CIM2HiDpiV1.HiDpiDrawPackFailures==packFailures);
        CIM2HiDpiV1.HiDpiGlyphSide=2048;
        Check("atlas growth retries packing without native raster",Fill(label,'G',wide)&&CIM2HiDpiV1.rasters==calls);
        CIM2HiDpiV1.HiDpiGlyphSide=1024;CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;
        Check("second full-atlas result preserves GDI geometry",!Fill(label,'H',wide));calls=CIM2HiDpiV1.rasters;
        Invoke("FontDrawReset");
        CIM2HiDpiV1.HiDpiGlyphSide=1024;CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;
        Check("atlas reset retries an old packing failure",Fill(label,'H',wide)&&CIM2HiDpiV1.rasters==calls+1);
        Invoke("FontDrawClear");CIM2HiDpiV1.fail=true;
        for(int i=0;i<1100;i++)Fill(label,(char)(0x1000+i),wide);
        calls=CIM2HiDpiV1.rasters;Fill(label,(char)(0x1000+1099),wide);
        Check("latest failure stays cached after entry pressure",CIM2HiDpiV1.rasters==calls);
        Fill(label,(char)0x1000,wide);
        Check("entry pressure evicts old failures while bounding storage",CIM2HiDpiV1.rasters==calls+1&&CIM2HiDpiV1.HiDpiDrawRasters.Count<=1024);
        Invoke("FontDrawClear");CIM2HiDpiV1.fail=false;CIM2HiDpiV1.largeMasks=true;
        for(int i=0;i<5;i++)Check("large unsupported masks preserve GDI "+i,!Fill(label,(char)(0x2000+i),wide));
        calls=CIM2HiDpiV1.rasters;Fill(label,(char)0x2004,wide);
        Check("latest large mask stays cached under byte pressure",CIM2HiDpiV1.rasters==calls);
        Fill(label,(char)0x2000,wide);
        Check("byte pressure evicts old masks and stays within four MiB",CIM2HiDpiV1.rasters==calls+1&&CIM2HiDpiV1.HiDpiDrawRasterBytes<=4*1024*1024);
        CIM2HiDpiV1.largeMasks=false;Invoke("FontDrawClear");
    }
    private static void PivotCase(string name,Vector2 pivot,Vector2 size,float phaseX,float phaseY,float deviceScale)
    {
        UILabel label=new UILabel();label.nativePivot=pivot;label.nativeSize=size;
        label.cachedTransform.scale=deviceScale;
        Vector3 nativeOffset=NativePivotOracle.Offset(label);
        Check(name+" native oracle multiplies x",nativeOffset.x==pivot.x*size.x);
        Check(name+" native oracle multiplies y",nativeOffset.y==pivot.y*size.y);
        BetterList<Vector3> v=V(30,70);BetterList<Vector2> u=U();BetterList<Color> c=C();
        Begin(label,false);Remember(label,name[0],v.buffer[3],new Rect(28,55,11,16));Draw(label,v,u,c);
        Check(name+" draws instead of silently falling back",u.buffer[0].x!=.1f);
        Check(name+" predicts final native pixel phase",CIM2HiDpiV1.phaseX==phaseX&&CIM2HiDpiV1.phaseY==phaseY);
        // Original UIGeometry.ApplyOffset was inspected: it adds this vector
        // to every vertex after OnFill and before its world/panel transform.
        for(int i=0;i<v.size;i++)v.buffer[i]=v.buffer[i]+nativeOffset;
        for(int i=0;i<v.size;i++)
        {
            Vector3 screen=label.cachedTransform.TransformPoint(v.buffer[i]);
            Check(name+" final screen edges are integer "+i,
                Math.Abs(screen.x-Math.Round(screen.x))<.0001&&Math.Abs(screen.y-Math.Round(screen.y))<.0001);
        }
        Vector3 rt=label.cachedTransform.TransformPoint(v.buffer[0]),lt=label.cachedTransform.TransformPoint(v.buffer[3]),rb=label.cachedTransform.TransformPoint(v.buffer[1]);
        Check(name+" no second scale after native pivot",Math.Abs(rt.x-lt.x-9)<.0001&&Math.Abs(rt.y-rb.y-14)<.0001);
        Check(name+" original frame properties retained",label.nativePivot.x==pivot.x&&label.nativePivot.y==pivot.y&&label.nativeSize.x==size.x&&label.nativeSize.y==size.y);
    }
    private static void MixedLabelCase(bool capacity)
    {
        Invoke("FontDrawReset");CIM2HiDpiV1.HiDpiGlyphLookup.Clear();
        CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;
        if(capacity){CIM2HiDpiV1.HiDpiGlyphX=1013;CIM2HiDpiV1.HiDpiGlyphY=1008;}
        UILabel label=new UILabel();BetterList<Vector3> v=V(10,80),second=V(30,80);
        BetterList<Vector2> u=U();BetterList<Color> c=C();
        for(int i=0;i<4;i++){v.Add(second.buffer[i]);u.Add(new Vector2(.1f,.2f));c.Add(new Color(.2f,.3f,.4f,.5f));}
        Begin(label,false);Remember(label,'a',v.buffer[3],new Rect(8,60,20,24));
        Invoke("FontDrawRemember",label,'b',24,4,v.buffer[7],capacity?new Rect(28,60,20,24):new Rect(30,70,8,10));
        Draw(label,v,u,c);
        Check("whole label retains one sampling path: "+(capacity?"atlas capacity":"cell overflow"),u.buffer[0].x==.1f&&u.buffer[4].x==.1f&&v.buffer[0].x==18&&v.buffer[4].x==38);
        int changed=label.changed;
        Invoke("FontDrawObserve",label,CIM2HiDpiV1.camera,new Vector3(.25f,0,0));
        Check("rolled back label is not marked device drawn",label.changed==changed);
        CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;
        Invoke("FontDrawReset");CIM2HiDpiV1.HiDpiGlyphLookup.Clear();
    }

    private static Vector2 DrawMaskUv(UILabel label,char character,Rect allowed)
    {
        BetterList<Vector3> vertices=V(10,80);
        BetterList<Vector2> uvs=U();
        Begin(label,false);
        Remember(label,character,vertices.buffer[3],allowed);
        Draw(label,vertices,uvs,C());
        return uvs.buffer[0];
    }

    private static void AtlasGrowthCases()
    {
        UILabel label=new UILabel();
        Rect bounds=new Rect(8,60,20,24);
        char existing=(char)0x400;
        Vector2 oldUv=DrawMaskUv(label,existing,bounds);
        Check("a previously packed mask is drawn",oldUv.x!=.1f);
        int rasters=CIM2HiDpiV1.rasters;
        Check("existing mask reuse avoids rasterization",Fill(label,existing,bounds)&&CIM2HiDpiV1.rasters==rasters);

        CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;
        int requests=CIM2HiDpiV1.HiDpiDrawGrowthRequests;
        int consumes=CIM2HiDpiV1.HiDpiDrawGrowthConsumes;
        int cachedRejects=CIM2HiDpiV1.HiDpiDrawPackCachedRejects;
        Check("physical capacity defers growth",!Fill(label,'T',bounds)&&CIM2HiDpiV1.HiDpiGlyphSide==1024);
        Check("a second key shares the same growth request",!Fill(label,'S',bounds));
        Check("same-side failure records a cache rejection",!Fill(label,'T',bounds)&&CIM2HiDpiV1.HiDpiDrawPackCachedRejects==cachedRejects+1);
        Check("growth requests are coalesced",CIM2HiDpiV1.HiDpiDrawGrowthRequests==requests+1);

        rasters=CIM2HiDpiV1.rasters;
        int version=CIM2HiDpiV1.HiDpiFontVersion;
        Invoke("FontDrawApplyGrowth");
        Invoke("FontDrawApplyGrowth");
        Check("safe update consumes one growth request",CIM2HiDpiV1.HiDpiDrawGrowthConsumes==consumes+1&&CIM2HiDpiV1.HiDpiGlyphSide==2048);
        Check("growth invalidates UVs once",CIM2HiDpiV1.HiDpiFontVersion==version+1);
        Vector2 grownUv=DrawMaskUv(label,existing,bounds);
        Check("existing mask retains physical coordinates",grownUv.x*2==oldUv.x&&grownUv.y*2==oldUv.y);
        Check("deferred keys can pack without further rasterization",Fill(label,'T',bounds)&&Fill(label,'S',bounds)&&CIM2HiDpiV1.rasters==rasters);

        CIM2HiDpiV1.HiDpiGlyphX=2047;CIM2HiDpiV1.HiDpiGlyphY=2047;
        Check("full maximum atlas preserves ordinary glyph geometry",!Fill(label,'Y',bounds));
        rasters=CIM2HiDpiV1.rasters;
        Check("maximum capacity failure stays cached",!Fill(label,'Y',bounds)&&CIM2HiDpiV1.rasters==rasters);
        Invoke("FontDrawApplyGrowth");
        Check("maximum atlas does not retry growth or invalidate UVs",CIM2HiDpiV1.HiDpiDrawGrowthConsumes==consumes+1&&CIM2HiDpiV1.HiDpiFontVersion==version+1);
        Check("raster cache retains its entry and byte bounds",CIM2HiDpiV1.HiDpiDrawRasters.Count<=1024&&CIM2HiDpiV1.HiDpiDrawRasterBytes<=4*1024*1024);

        CIM2HiDpiV1.HiDpiGlyphSide=1024;
        CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;
        SystemInfo.maxTextureSize=1024;
        Check("hardware maximum blocks growth",!Fill(label,'W',bounds)&&!CIM2HiDpiV1.HiDpiDrawGrowRequested);
        SystemInfo.maxTextureSize=2048;
        Check("physical capacity can request growth again",!Fill(label,'Q',bounds)&&CIM2HiDpiV1.HiDpiDrawGrowRequested);
        Invoke("FontDrawReset");
        Check("atlas reset drops an obsolete request",!CIM2HiDpiV1.HiDpiDrawGrowRequested);
    }
    private static void DevicePixelSamplingCase(string backend,float offset)
    {
        UnityEngine.SystemInfo.graphicsDeviceVersion=backend;
        Invoke("FontDrawReset");CIM2HiDpiV1.HiDpiGlyphLookup.Clear();
        CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;
        UILabel label=new UILabel();BetterList<Vector3> vertices=V(10,80);BetterList<Vector2> uv=U();
        Begin(label,false);Remember(label,'\uE123',vertices.buffer[3],new Rect(8,60,20,24));Draw(label,vertices,uv,C());
        Check(backend+" keeps complete device glyph",uv.buffer[0].x!=.1f);
        Check(backend+" aligns raster origin",Math.Abs(vertices.buffer[3].x-(9-offset))<.0001&&Math.Abs(vertices.buffer[3].y-(80+offset))<.0001);
        if(offset!=0)
        {
            CIM2HiDpiV1.GlyphAtlasEntry entry=null;
            foreach(DictionaryEntry item in CIM2HiDpiV1.HiDpiGlyphLookup)if(((CIM2HiDpiV1.GlyphAtlasEntry)item.Value).ch=='\uE123')entry=(CIM2HiDpiV1.GlyphAtlasEntry)item.Value;
            Check("sampling fixture has original mask",entry!=null);
            float left=vertices.buffer[3].x,right=vertices.buffer[0].x;
            for(int x=0;x<entry.bitmap.width;x++)
            {
                // D3D9 pixel centers are integer screen coordinates. Texture
                // centers are entry+x+.5. Derive sampling from actual geometry/UV.
                float texel=(uv.buffer[3].x+(9+x-left)/(right-left)*(uv.buffer[0].x-uv.buffer[3].x))*CIM2HiDpiV1.HiDpiGlyphSide-entry.x-.5f;
                int first=(int)Math.Floor(texel);float fraction=texel-first;
                float a=first<0||first>=entry.bitmap.width?0:entry.bitmap.alpha[first];
                float b=first+1<0||first+1>=entry.bitmap.width?0:entry.bitmap.alpha[first+1];
                float sampled=a*(1-fraction)+b*fraction;
                Check("device preserves every coverage column "+x,Math.Abs(sampled-entry.bitmap.alpha[x])<.01f);
            }
        }
        UnityEngine.SystemInfo.graphicsDeviceVersion="OpenGL 4.6";
        Invoke("FontDrawReset");CIM2HiDpiV1.HiDpiGlyphLookup.Clear();
    }
    public static int Main()
    {
        try
        {
            Check("draw layer exists",typeof(CIM2HiDpiV1).GetMethod("FontDrawBegin",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!=null);
            DevicePixelSamplingCase("Direct3D 9.0c [test]",.5f);
            DevicePixelSamplingCase("Direct3D 11.0 [test]",0);
            DevicePixelSamplingCase("OpenGL 4.6",0);
            MixedLabelCase(false);MixedLabelCase(true);
            PivotCase("center",new Vector2(-.5f,.5f),new Vector2(7.5f,5.5f),.25f,.25f,1);
            PivotCase("right",new Vector2(-1,0),new Vector2(7.75f,5.5f),.25f,0,1);
            PivotCase("middle right",new Vector2(-1,.5f),new Vector2(7.75f,5.5f),.25f,.25f,1);
            PivotCase("bottom right",new Vector2(-1,1),new Vector2(7.75f,5.25f),.25f,.75f,1);
            PivotCase("scaled center",new Vector2(-.5f,.5f),new Vector2(7.5f,5.5f),.5f,0,1.5f);
            Invoke("FontDrawFlush");CIM2HiDpiV1.uploads=0;
            UILabel label=new UILabel();BetterList<Vector3> v=V(10,80);BetterList<Vector2> u=U();BetterList<Color> c=C();
            Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(8,60,20,24));
            Check("Begin defers uploads",CIM2HiDpiV1.Pending());
            for(int i=0;i<4;i++){Vector3 p=v.buffer[i];p.x+=.25f;p.y-=.5f;v.buffer[i]=p;}
            Draw(label,v,u,c);
            Check("pixel mask uses final pivot/alignment phase",CIM2HiDpiV1.phaseX==.25f&&CIM2HiDpiV1.phaseY==.5f);
            Check("complete descending mask replaces quad",v.buffer[0].x-v.buffer[3].x==9&&v.buffer[0].y-v.buffer[1].y==14);
            Check("replacement has integer screen edges",v.buffer[3].x==(float)Math.Floor(v.buffer[3].x)&&v.buffer[3].y==(float)Math.Floor(v.buffer[3].y));
            Check("all stream lengths retained",v.size==4&&u.size==4&&c.size==4);
            Check("colors retained",c.buffer[0].a==.5f&&c.buffer[0].r==.2f);
            Check("UV provider updated",u.buffer[0].x!=.1f);
            Check("OnFill does not upload",CIM2HiDpiV1.uploads==0);
            Invoke("FontDrawObserve",label,CIM2HiDpiV1.camera,new Vector3(3,4,0));Check("integer parent movement does not invalidate",label.changed==0);
            Invoke("FontDrawObserve",label,CIM2HiDpiV1.camera,new Vector3(3.25f,4,0));Check("fractional parent movement invalidates drawn geometry",label.changed==1);
            Invoke("FontDrawFlush");Invoke("FontDrawFlush");Check("one upload for a panel",CIM2HiDpiV1.uploads==1&&!CIM2HiDpiV1.Pending());
            int calls=CIM2HiDpiV1.rasters;
            v=V(12.25f,79.5f);u=U();Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(10,60,20,24));Draw(label,v,u,C());
            Check("integer movement reuses phase cache",CIM2HiDpiV1.rasters==calls);
            CIM2HiDpiV1.HiDpiViewportGeneration++;
            Invoke("FontDrawObserve",label,CIM2HiDpiV1.camera,new Vector3(0,0,0));Check("viewport scale generation invalidates device geometry",label.changed==2);
            foreach(char ch in "gjpqy")
            {v=V(10,80);u=U();Begin(label,false);Remember(label,ch,v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("descender complete "+ch,v.buffer[0].y-v.buffer[1].y==14);}
            v=V(10,80);u=U();Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(10,70,8,10));Draw(label,v,u,C());Check("cell overflow falls back without crop",v.buffer[0].x==18&&v.buffer[1].y==70&&u.buffer[0].x==.1f);
            v=V(10,80);u=U();Begin(label,true);Remember(label,'g',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("HUD is excluded",u.buffer[0].x==.1f);
            label.effectStyle=UILabel.Effect.Shadow;v=V(10,80);u=U();Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("shadow is excluded",u.buffer[0].x==.1f);label.effectStyle=UILabel.Effect.None;
            CIM2HiDpiV1.camera.orthographic=false;v=V(10,80);u=U();Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("perspective is excluded",u.buffer[0].x==.1f);CIM2HiDpiV1.camera.orthographic=true;
            v=V(10,80);v.buffer[0]=new Vector3(18,81,0);u=U();Begin(label,false);Remember(label,'g',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("rotated quad is excluded",u.buffer[0].x==.1f);
            CIM2HiDpiV1.fail=true;v=V(10,80);u=U();Begin(label,false);Remember(label,'Z',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("backend failure keeps GDI quad",u.buffer[0].x==.1f);CIM2HiDpiV1.fail=false;
            ObservedBounds(392.1458f,395.361084f,392,395,"comma");
            ObservedBounds(385.138824f,392.263824f,385,392,"four");
            ObservedBounds(49.16525f,59.85277f,49,60,"six");
            BlankSpaceCase();TransparentBorderCase();LineBoundsCase(4,true);LineBoundsCase(2.3f,true);LineBoundsCase(1.3f,true);LineBoundsCase(.3f,false);LineBoundsCase(0,false);
            LineBoundsCase(0,true,'—','大');LineBoundsCase(0,false,'—','太');
            CachedFallbackCases();
            RasterCacheLifetimeCases();
            int oldCount=CIM2HiDpiV1.HiDpiGlyphEntryCount;
            CIM2HiDpiV1.HiDpiGlyphX=1023;CIM2HiDpiV1.HiDpiGlyphY=1023;v=V(10,80);u=U();Begin(label,false);Remember(label,'X',v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());Check("atlas full falls back without reset or grow",u.buffer[0].x==.1f&&CIM2HiDpiV1.HiDpiGlyphEntryCount==oldCount&&CIM2HiDpiV1.HiDpiGlyphSide==1024);
            CIM2HiDpiV1.HiDpiGlyphX=1;CIM2HiDpiV1.HiDpiGlyphY=1;CIM2HiDpiV1.HiDpiGlyphRow=0;CIM2HiDpiV1.HiDpiGlyphLookup.Clear();Invoke("FontDrawReset");
            for(int i=0;i<540;i++){v=V(10,80);u=U();Begin(label,false);Remember(label,(char)(0x400+i),v.buffer[3],new Rect(8,60,20,24));Draw(label,v,u,C());}
            Check("masks beyond the 512th key fit without atlas growth",CIM2HiDpiV1.HiDpiGlyphLookup.Count==540&&CIM2HiDpiV1.HiDpiGlyphSide==1024);
            for(int i=0;i<1040;i++)Invoke("FontDrawObserve",new UILabel(),CIM2HiDpiV1.camera,new Vector3(0,0,0));
            Check("live labels can retain observations independently of atlas capacity",CIM2HiDpiV1.HiDpiDrawWatches.Count==1041);
            UILabel lateLabel=new UILabel();
            Check("a later label reuses an existing mask",Fill(lateLabel,(char)0x400,new Rect(8,60,20,24)));
            Invoke("FontDrawObserve",lateLabel,CIM2HiDpiV1.camera,new Vector3(.25f,0,0));
            Check("a later label retains fractional movement invalidation",lateLabel.changed==1);
            Invoke("FontDrawFlush");Check("many labels share one later upload",CIM2HiDpiV1.uploads==2);Invoke("FontDrawClear");
            AtlasGrowthCases();
            Console.WriteLine("PASS screen-space complete-support draw checks="+checks+" runtime="+Environment.Version);return 0;
        }
        catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
    }
}

public class BetterList<T>{public T[] buffer=new T[16];public int size;public void Add(T v){buffer[size++]=v;}}
public class UIWidget
{public Vector2 nativePivot=new Vector2(0,0),nativeSize=new Vector2(1,1);public virtual Vector2 pivotOffset{get{return nativePivot;}}public virtual Vector2 relativeSize{get{return nativeSize;}}}
public class UILabel:UIWidget
{public enum Effect{None,Shadow,Outline} public Effect effectStyle;public int changed;public void MarkAsChanged(){changed++;}public Transform cachedTransform=new Transform();public GameObject gameObject=new GameObject();}
public static class NativePivotOracle
{public static Vector3 Offset(UIWidget label){return new Vector3();}}
public static partial class CIM2HiDpiV1
{
    internal sealed class GlyphBitmap{internal int width=8,height=10,left=0,top=10,advance=0;internal byte[] alpha;}
    internal sealed class GlyphAtlasEntry{internal GlyphBitmap bitmap;internal int x,y,pixels;internal char ch;}
    internal static Texture2D HiDpiGlyphTexture=new Texture2D();internal static int HiDpiGlyphSide=1024,HiDpiGlyphX=1,HiDpiGlyphY=1,HiDpiGlyphRow,HiDpiGlyphEntryCount,HiDpiGlyphInkCount;
    internal static GlyphAtlasEntry[] HiDpiGlyphEntries=new GlyphAtlasEntry[16];internal static Hashtable HiDpiGlyphLookup=new Hashtable();internal static bool HiDpiGlyphUploadDirty;
    internal static Camera camera=new Camera();internal static bool fail,largeMasks;internal static int rasters,uploads;internal static float phaseX,phaseY;
    internal static int HiDpiViewportGeneration=0;
    internal static int HiDpiFontVersion;
    internal static void GlyphGrow(){HiDpiGlyphSide*=2;HiDpiFontVersion++;}
    internal static void FontEnsureLabelTracked(UILabel label){}
    internal static bool HiDpiActive(){return true;}internal static UILabel.Effect FontTextEffect(UILabel l){return l.effectStyle;}internal static Camera FontCameraForLayer(int layer){return camera;}
    internal static GlyphBitmap GlyphReference(char ch,int p){return new GlyphBitmap();}internal static GlyphBitmap GlyphVisualReference(char ch,int p){return GlyphReference(ch,p);}internal static int GlyphAtlasRasterSize(char ch,int p){return p;}
    internal static bool GlyphDrawRaster(char ch,int p,float scale,float px,float py,out GlyphBitmap b){rasters++;phaseX=px;phaseY=py;b=null;if(fail)return false;b=new GlyphBitmap();b.width=largeMasks?1024:9;b.height=largeMasks?1024:14;b.left=-1;b.top=10;b.alpha=new byte[b.width*b.height];for(int i=0;i<b.alpha.Length;i++)b.alpha[i]=255;
        if(ch==' '){b.width=0;b.height=0;b.alpha=new byte[0];return true;}
        if(ch=='\uE123'){byte[] pattern={255,64,0,128,255,16,0,64,1};for(int i=0;i<b.alpha.Length;i++)b.alpha[i]=pattern[i%b.width];}
        if(ch=='—'||ch=='大'||ch=='太'){
            for(int y=0;y<b.height;y++){
                if(ch=='—')b.alpha[y*b.width+b.width-1]=(byte)(y==4?16:y==5?32:0);
                else b.alpha[y*b.width]=(byte)(y==4?(ch=='太'?1:0):y==5?0:255);
            }
        }
        if(ch=='\u5c90')Array.Clear(b.alpha,0,b.alpha.Length);
        if(ch=='\u5cf0'||ch=='\u5ce1'){
            for(int i=0;i<b.alpha.Length;i++){
                int x=i%b.width,y=i/b.width;
                b.alpha[i]=(byte)((x==0||y==0||x==b.width-1||y==b.height-1)?0:1+i);
            }
            if(ch=='\u5ce1')b.alpha[b.width]=1;
        }
        return true;}
    private static bool GlyphHasInk(GlyphBitmap b){if(b==null||b.alpha==null)return false;foreach(byte a in b.alpha)if(a!=0)return true;return false;}
    internal static Color[] GlyphUploadPixels(GlyphBitmap b){return new Color[b.width*b.height];}internal static void GlyphUpload(){if(HiDpiGlyphUploadDirty){uploads++;HiDpiGlyphUploadDirty=false;}}
    internal static bool Pending(){FieldInfo f=typeof(CIM2HiDpiV1).GetField("HiDpiDrawUploadPending",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);return f!=null&&(bool)f.GetValue(null);}
}
namespace UnityEngine
{
    public struct Vector2{public float x,y;public Vector2(float a,float b){x=a;y=b;}public static implicit operator Vector3(Vector2 v){return new Vector3(v.x,v.y,0);}}
    public struct Vector3{public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;}public static Vector3 operator +(Vector3 a,Vector3 b){return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);}public static Vector3 operator -(Vector3 a,Vector3 b){return new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);}}
    public struct Rect{public float x,y,width,height;public Rect(float a,float b,float c,float d){x=a;y=b;width=c;height=d;}}
    public struct Color{public float r,g,b,a;public Color(float x,float y,float z,float w){r=x;g=y;b=z;a=w;}}
    public class GameObject{public int layer;}
    public struct Matrix4x4
    {
        public float m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33;
        public static Matrix4x4 identity { get {return new Matrix4x4{m00=1,m11=1,m22=1,m33=1};} }
    }
    public class Transform{public float scale=1;public Matrix4x4 localToWorldMatrix{get{return new Matrix4x4{m00=scale,m11=scale,m22=1,m33=1};}}public Vector3 TransformPoint(Vector3 v){return new Vector3(v.x*scale,v.y*scale,v.z);}public Vector3 InverseTransformPoint(Vector3 v){return new Vector3(v.x/scale,v.y/scale,v.z);}}
    public class RenderTexture{public int width=100,height=100;}
    public class Camera{public bool orthographic=true;public RenderTexture targetTexture;public Matrix4x4 worldToCameraMatrix{get{return Matrix4x4.identity;}}public Matrix4x4 projectionMatrix{get{return Matrix4x4.identity;}}public Rect pixelRect{get{return new Rect(0,0,100,100);}}public Vector3 WorldToScreenPoint(Vector3 v){return v;}public Vector3 ScreenToWorldPoint(Vector3 v){return v;}}
    public class Texture2D{public void SetPixels(int x,int y,int w,int h,Color[] c){}}
    public static class Screen{public static int width=100,height=100;}
    public static class SystemInfo{public static int maxTextureSize=2048;public static string graphicsDeviceVersion="OpenGL 4.6";}
}
