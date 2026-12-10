using System;
using System.Collections;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class FontDrawRecord
    {internal char ch;internal int pixels,index,blankBefore,blankAfter,deviceTop;internal Vector3 oldLeftTop;internal Rect allowed;internal float leftRoom,rightRoom,deviceLeft,deviceRight;internal bool previousDevice;internal GlyphBitmap deviceMask;}
    internal sealed class FontDrawUse
    {internal int blankStart,blankEnd=-1;internal Camera camera;internal bool affineRejected;internal ArrayList glyphs=new ArrayList();}
    internal sealed class FontDrawWatch
    {
        internal Camera camera;
        internal int x,y,generation;
        internal bool drawn,affineSensitive,projectionUnavailable;
        internal Matrix4x4 paintedWorld;
        internal FontDrawCameraProjection paintedCamera;
    }
    internal sealed class FontDrawRasterUse
    {internal GlyphBitmap bitmap;internal int packFailedSide;}
    internal static Hashtable HiDpiDrawLabels=new Hashtable(FontLabelIdentityComparer.Instance);
    internal static Hashtable HiDpiDrawWatches=new Hashtable(FontLabelIdentityComparer.Instance);
    internal static Hashtable HiDpiDrawRasters=new Hashtable();
    internal static Queue HiDpiDrawRasterKeys=new Queue();
    internal const int HiDpiDrawRasterLimit=1024,HiDpiDrawRasterByteLimit=4*1024*1024;
    internal static int HiDpiDrawRasterBytes,HiDpiDrawRasterCalls,HiDpiDrawRasterHits,HiDpiDrawRasterFailures,HiDpiDrawPackFailures;
    internal static bool HiDpiDrawUploadPending,HiDpiDrawGrowRequested;
    private static int HiDpiDrawPixelOriginMode;
    internal static int HiDpiDrawMaskCount;
    internal static int HiDpiDrawBoundsRejects,HiDpiDrawLabelsComplete,HiDpiDrawLabelsFallback;
    internal static int HiDpiDrawPackCachedRejects,HiDpiDrawGrowthRequests,HiDpiDrawGrowthConsumes;
    internal static string FontDrawStatus()
    {
        return " drawMasks="+HiDpiDrawMaskCount+" drawBoundsRejects="+HiDpiDrawBoundsRejects+
            " drawLabelsComplete="+HiDpiDrawLabelsComplete+" drawLabelsFallback="+HiDpiDrawLabelsFallback+
            " drawRasterFailures="+HiDpiDrawRasterFailures+" drawPackFailures="+HiDpiDrawPackFailures+
            " drawPackCachedRejects="+HiDpiDrawPackCachedRejects+
            " drawGrowthRequests="+HiDpiDrawGrowthRequests+" drawGrowthConsumes="+HiDpiDrawGrowthConsumes+
            " drawCameraSnapshots="+HiDpiDrawCameraSnapshots+" drawAffineMatrices="+HiDpiDrawAffineMatrices+
            " drawAffineInvalidations="+HiDpiDrawAffineInvalidations;
    }
    // OnFill runs on the main thread. Reuse bounded rollback storage rather
    // than allocating a vertex/UV snapshot for every label rebuild.
    private static Vector3[] HiDpiDrawSavedVertices=new Vector3[0];
    private static Vector2[] HiDpiDrawSavedUvs=new Vector2[0];

    internal struct FontDrawCameraProjection
    {
        internal Matrix4x4 view,projection;
        internal Rect viewport;
        internal Camera camera;
        internal RenderTexture target;
        internal int width,height;
    }

    private static int HiDpiDrawObserveBatchDepth;
    private static FontDrawCameraProjection HiDpiDrawBatchProjection;
    internal static int HiDpiDrawCameraSnapshots,HiDpiDrawAffineMatrices,HiDpiDrawAffineInvalidations;

    internal static void FontDrawBeginObservationBatch()
    {
        if(HiDpiDrawObserveBatchDepth++==0)HiDpiDrawBatchProjection=new FontDrawCameraProjection();
    }

    internal static void FontDrawEndObservationBatch()
    {
        if(--HiDpiDrawObserveBatchDepth==0)HiDpiDrawBatchProjection=new FontDrawCameraProjection();
    }

    private static FontDrawCameraProjection FontDrawCameraState(Camera camera,bool allowBatch)
    {
        bool batch=allowBatch && HiDpiDrawObserveBatchDepth>0;
        if(batch && System.Object.ReferenceEquals(HiDpiDrawBatchProjection.camera,camera))
            return HiDpiDrawBatchProjection;
        RenderTexture target=camera.targetTexture;
        var state=new FontDrawCameraProjection{
            camera=camera,view=camera.worldToCameraMatrix,projection=camera.projectionMatrix,
            viewport=camera.pixelRect,target=target,
            width=target==null?Screen.width:target.width,
            height=target==null?Screen.height:target.height};
        HiDpiDrawCameraSnapshots++;
        if(batch)HiDpiDrawBatchProjection=state;
        return state;
    }

    private static bool FontDrawLinearEqual(Matrix4x4 a,Matrix4x4 b)
    {
        return a.m00==b.m00 && a.m01==b.m01 && a.m02==b.m02 &&
            a.m10==b.m10 && a.m11==b.m11 && a.m12==b.m12 &&
            a.m20==b.m20 && a.m21==b.m21 && a.m22==b.m22;
    }

    private static bool FontDrawMatrixEqual(Matrix4x4 a,Matrix4x4 b)
    {
        return FontDrawLinearEqual(a,b) && a.m03==b.m03 && a.m13==b.m13 && a.m23==b.m23 &&
            a.m30==b.m30 && a.m31==b.m31 && a.m32==b.m32 && a.m33==b.m33;
    }

    private static bool FontDrawAffine(Matrix4x4 p)
    {return p.m30==0 && p.m31==0 && p.m32==0 && p.m33==1;}

    private static bool FontDrawSameCameraState(FontDrawCameraProjection a,FontDrawCameraProjection b)
    {
        if(!System.Object.ReferenceEquals(a.camera,b.camera) ||
            !System.Object.ReferenceEquals(a.target,b.target) || a.width!=b.width || a.height!=b.height ||
            a.viewport.x!=b.viewport.x || a.viewport.y!=b.viewport.y ||
            a.viewport.width!=b.viewport.width || a.viewport.height!=b.viewport.height ||
            !FontDrawMatrixEqual(a.projection,b.projection))return false;
        // Translation through a conventional orthographic camera only changes
        // the projected origin (checked by the phase observer).
        return FontDrawAffine(a.projection) && FontDrawAffine(a.view) && FontDrawAffine(b.view)
            ? FontDrawLinearEqual(a.view,b.view) : FontDrawMatrixEqual(a.view,b.view);
    }

    private static Matrix4x4 FontDrawWorldMatrix(UILabel label)
    {
        HiDpiDrawAffineMatrices++;
        return label.cachedTransform.localToWorldMatrix;
    }

    internal static void FontDrawObserve(UILabel label,Camera camera,Vector3 projectedOrigin)
    {
        if(label==null)return;
        FontDrawWatch watch=HiDpiDrawWatches[label] as FontDrawWatch;
        if(camera==null || !camera.orthographic || !FontDrawPoint(projectedOrigin))
        {
            if(watch!=null)
            {
                if(watch.drawn)label.MarkAsChanged();
                watch.projectionUnavailable|=watch.affineSensitive;
                watch.drawn=false;watch.affineSensitive=false;
                watch.paintedCamera=new FontDrawCameraProjection();
            }
            return;
        }
        if(watch==null)
        {
            // Measurement can precede native panel creation or painting.
            // Join the label tracker before storing a strong watch reference.
            FontEnsureLabelTracked(label);
            watch=new FontDrawWatch();HiDpiDrawWatches[label]=watch;
        }
        // Reuse the projection already made while measuring the label. Integer
        // screen translation keeps a cached device mask's fractional phase.
        int x=(int)Math.Round((projectedOrigin.x-Math.Floor(projectedOrigin.x))*4.0)%4;
        int y=(int)Math.Round((projectedOrigin.y-Math.Floor(projectedOrigin.y))*4.0)%4;
        bool changed=watch.camera!=camera || watch.x!=x || watch.y!=y || watch.generation!=HiDpiViewportGeneration;
        bool affineChanged=watch.projectionUnavailable || (watch.affineSensitive &&
            (!FontDrawLinearEqual(watch.paintedWorld,FontDrawWorldMatrix(label)) ||
             !FontDrawSameCameraState(watch.paintedCamera,FontDrawCameraState(camera,false))));
        if(affineChanged || (watch.drawn && changed))
        {
            if(affineChanged)HiDpiDrawAffineInvalidations++;
            label.MarkAsChanged();watch.drawn=false;watch.affineSensitive=false;watch.projectionUnavailable=false;
            watch.paintedCamera=new FontDrawCameraProjection();
        }
        watch.camera=camera;watch.x=x;watch.y=y;watch.generation=HiDpiViewportGeneration;
    }

    internal static void FontDrawBegin(UILabel label,bool hud)
    {
        if(label==null)return;
        HiDpiDrawLabels.Remove(label);
        FontDrawWatch watch=HiDpiDrawWatches[label] as FontDrawWatch;if(watch!=null){watch.drawn=false;watch.affineSensitive=false;watch.paintedCamera=new FontDrawCameraProjection();}
        if(hud || !HiDpiActive() || FontTextEffect(label)!=UILabel.Effect.None)return;
        Camera camera=FontCameraForLayer(label.gameObject.layer);
        if(camera==null || !camera.orthographic)return;
        if(HiDpiDrawLabels.Count>=1024)return;
        FontDrawUse use=new FontDrawUse();use.camera=camera;HiDpiDrawLabels[label]=use;
        // Print requests raw references before the final OnFill geometry exists.
        // Defer those requests as well as the device masks to one panel flush.
        HiDpiDrawUploadPending=true;
    }

    internal static void FontDrawRemember(UILabel label,char ch,int pixels,int vertexIndex,Vector3 oldLeftTop,Rect allowedLocal)
    {
        if(label==null)return;
        FontDrawUse use=HiDpiDrawLabels[label] as FontDrawUse;if(use==null)return;
        if(vertexIndex<0 || allowedLocal.width<=0 || allowedLocal.height<=0 || use.glyphs.Count>=4096)return;
        if(ch==' ')
        {
            // A source space can occupy a real atlas cell with zero coverage.
            // Its transparent quad already preserves layout and needs no device mask.
            int spaceKey=(GlyphAtlasRasterSize(ch,pixels)<<16)|ch;
            GlyphAtlasEntry space=HiDpiGlyphLookup[spaceKey] as GlyphAtlasEntry;
            if(space!=null && space.bitmap!=null && space.bitmap.alpha!=null && !GlyphHasInk(space.bitmap))
            {
                if(use.blankEnd!=vertexIndex)use.blankStart=vertexIndex;
                use.blankEnd=vertexIndex+4;
                if(use.glyphs.Count>0)
                {
                    FontDrawRecord last=(FontDrawRecord)use.glyphs[use.glyphs.Count-1];
                    if(last.index+4==use.blankStart)last.blankAfter=use.blankEnd-use.blankStart;
                }
                return;
            }
        }
        FontDrawRecord item=new FontDrawRecord();item.ch=ch;item.pixels=pixels;item.index=vertexIndex;
        if(use.blankEnd==vertexIndex)item.blankBefore=vertexIndex-use.blankStart;
        item.oldLeftTop=oldLeftTop;item.allowed=allowedLocal;use.glyphs.Add(item);
    }

    internal static void FontDrawLineBounds(UILabel label,BetterList<Vector3> vertices,int start,int end,Rect allocated)
    {
        if(label==null || vertices==null || start<0 || end>vertices.size || end-start<4)return;
        FontDrawUse use=HiDpiDrawLabels[label] as FontDrawUse;
        if(use==null)return;
        // Records are appended in vertex order. Completed rows precede this one.
        for(int k=use.glyphs.Count-1;k>=0;k--)
        {
            FontDrawRecord record=(FontDrawRecord)use.glyphs[k];
            int i=record.index;
            if(i<start)break;
            if(i+3>=end)continue;
            Vector3 lt=vertices.buffer[i+3];
            float left=allocated.x,right=allocated.x+allocated.width;
            int before=i-4-record.blankBefore,after=i+4+record.blankAfter;
            if(before>=start)left=Math.Max(left,(vertices.buffer[before].x+lt.x)*.5f);
            if(after+3<end)right=Math.Min(right,(vertices.buffer[i].x+vertices.buffer[after+3].x)*.5f);
            // Between two recorded glyphs, the final device masks determine
            // the boundary. Edges against the row or an
            // untracked quad keep their original unrounded protection.
            record.previousDevice=before>=start && k>0 && ((FontDrawRecord)use.glyphs[k-1]).index==before;
            record.leftRoom=record.previousDevice
                ? Math.Max(0,left-allocated.x) : 0;
            record.rightRoom=after+3<end && k+1<use.glyphs.Count && ((FontDrawRecord)use.glyphs[k+1]).index==after
                ? Math.Max(0,allocated.x+allocated.width-right) : 0;
            record.oldLeftTop=lt;
            record.allowed=new Rect(left,allocated.y,right-left,allocated.height);
        }
    }

    private static bool FontDrawFinite(float value)
    {return !Single.IsNaN(value) && !Single.IsInfinity(value);}

    private static bool FontDrawPoint(Vector3 value)
    {return FontDrawFinite(value.x)&&FontDrawFinite(value.y)&&FontDrawFinite(value.z);}

    private static bool FontDrawHasCoverage(byte[] alpha,int first,int count,int step)
    {
        for(int n=0;n<count;n++,first+=step)if(alpha[first]!=0)return true;
        return false;
    }

    private static void FontDrawTrimTransparentBorder(GlyphBitmap mask)
    {
        int width=mask.width,height=mask.height;
        if(width==0 || height==0)return;
        byte[] alpha=mask.alpha;
        int top=0,bottom=height,left=0,right=width;
        while(top<bottom && !FontDrawHasCoverage(alpha,top*width,width,1))top++;
        if(top==height)
        {
            mask.width=0;mask.height=0;mask.alpha=new byte[0];
            return;
        }
        while(!FontDrawHasCoverage(alpha,(bottom-1)*width,width,1))bottom--;
        while(!FontDrawHasCoverage(alpha,top*width+left,bottom-top,width))left++;
        while(!FontDrawHasCoverage(alpha,top*width+right-1,bottom-top,width))right--;
        if(top==0 && bottom==height && left==0 && right==width)return;
        // DirectWrite's bounds can include completely transparent perimeter
        // texels. Retain every nonzero grayscale value at its device position.
        int inkWidth=right-left,inkHeight=bottom-top;
        byte[] ink=new byte[inkWidth*inkHeight];
        for(int y=0;y<inkHeight;y++)Array.Copy(alpha,(y+top)*width+left,ink,y*inkWidth,inkWidth);
        mask.left+=left;mask.top-=top;
        mask.width=inkWidth;mask.height=inkHeight;mask.alpha=ink;
    }

    private static FontDrawRasterUse FontDrawRaster(string key,char ch,int pixels,int scaleKey,int phaseX,int phaseY)
    {
        FontDrawRasterUse use=HiDpiDrawRasters[key] as FontDrawRasterUse;
        if(use!=null){HiDpiDrawRasterHits++;return use;}
        use=new FontDrawRasterUse();GlyphBitmap mask;
        HiDpiDrawRasterCalls++;
        if(GlyphDrawRaster(ch,pixels,scaleKey/1024.0f,phaseX*.25f,phaseY*.25f,out mask))
        {
            FontDrawTrimTransparentBorder(mask);
            use.bitmap=mask;
        }
        else HiDpiDrawRasterFailures++;
        int bytes=use.bitmap==null || use.bitmap.alpha==null ? 0 : use.bitmap.alpha.Length;
        // The native backend bounds a mask to 1 MiB. Keep failures as entries
        // too, so a stable unsupported glyph does not re-enter it every fill.
        if(bytes>HiDpiDrawRasterByteLimit)return use;
        while(HiDpiDrawRasters.Count>=HiDpiDrawRasterLimit || HiDpiDrawRasterBytes+bytes>HiDpiDrawRasterByteLimit)
        {
            string oldest=(string)HiDpiDrawRasterKeys.Dequeue();
            FontDrawRasterUse drop=(FontDrawRasterUse)HiDpiDrawRasters[oldest];
            if(drop.bitmap!=null && drop.bitmap.alpha!=null)HiDpiDrawRasterBytes-=drop.bitmap.alpha.Length;
            HiDpiDrawRasters.Remove(oldest);
        }
        HiDpiDrawRasters[key]=use;HiDpiDrawRasterKeys.Enqueue(key);HiDpiDrawRasterBytes+=bytes;
        return use;
    }

    private static void FontDrawClearRasters()
    {HiDpiDrawRasters.Clear();HiDpiDrawRasterKeys.Clear();HiDpiDrawRasterBytes=0;}

    private static bool FontDrawFindSlot(GlyphBitmap mask,int side,out int x,out int y,out int row)
    {
        x=HiDpiGlyphX;y=HiDpiGlyphY;row=HiDpiGlyphRow;
        if(x+mask.width+1>side){x=1;y+=row+2;row=0;}
        return x+mask.width+1<=side && y+mask.height+1<=side;
    }

    private static GlyphAtlasEntry FontDrawPack(string key,char ch,int pixels,GlyphBitmap mask)
    {
        if(HiDpiGlyphTexture==null || mask.width<=0 || mask.height<=0)return null;
        int x,y,row;
        if(!FontDrawFindSlot(mask,HiDpiGlyphSide,out x,out y,out row))
        {
            if(!HiDpiDrawGrowRequested && HiDpiGlyphSide==1024 && SystemInfo.maxTextureSize>=2048 &&
                FontDrawFindSlot(mask,2048,out x,out y,out row))
            {
                HiDpiDrawGrowRequested=true;
                HiDpiDrawGrowthRequests++;
            }
            return null;
        }
        GlyphAtlasEntry entry=new GlyphAtlasEntry();entry.bitmap=mask;entry.ch=ch;entry.pixels=pixels;entry.x=x;entry.y=y;
        // Never grow/repack a texture while an OnFill holds existing raw UVs.
        HiDpiGlyphTexture.SetPixels(x,y,mask.width,mask.height,GlyphUploadPixels(mask));
        if(HiDpiGlyphEntryCount==HiDpiGlyphEntries.Length)
        {
            GlyphAtlasEntry[] next=new GlyphAtlasEntry[Math.Max(16,HiDpiGlyphEntries.Length*2)];
            Array.Copy(HiDpiGlyphEntries,next,HiDpiGlyphEntries.Length);HiDpiGlyphEntries=next;
        }
        HiDpiGlyphEntries[HiDpiGlyphEntryCount++]=entry;
        HiDpiGlyphLookup[key]=entry;HiDpiDrawMaskCount++;HiDpiGlyphInkCount++;
        HiDpiGlyphX=x+mask.width+2;HiDpiGlyphY=y;HiDpiGlyphRow=Math.Max(row,mask.height);
        HiDpiGlyphUploadDirty=true;HiDpiDrawUploadPending=true;
        return entry;
    }

    private static bool FontDrawAllowed(Camera camera,Transform transform,FontDrawRecord record,Vector3 delta,
        float left,float bottom,float right,float top,float z)
    {
        Rect box=record.allowed;
        if(box.width<=0 || box.height<=0)return false;
        Vector3 a=camera.WorldToScreenPoint(transform.TransformPoint(new Vector3(box.x+delta.x,box.y+delta.y,z)));
        Vector3 b=camera.WorldToScreenPoint(transform.TransformPoint(new Vector3(box.x+box.width+delta.x,box.y+box.height+delta.y,z)));
        if(!FontDrawPoint(a)||!FontDrawPoint(b))return false;
        float minX=Math.Min(a.x,b.x),maxX=Math.Max(a.x,b.x);
        if(a.x<b.x && (left<minX-.01f || right>maxX+.01f))
        {
            float pixelsPerUnit=(b.x-a.x)/box.width;
            // Old source midpoints need not match the device glyph widths. The
            // caller checks actual adjacent masks after projection; retain the
            // hard row edge on any side where that later check applies.
            minX-=record.leftRoom*pixelsPerUnit;
            maxX+=record.rightRoom*pixelsPerUnit;
        }
        return left>=minX-.01f && right<=maxX+.01f &&
            bottom>=Math.Min(a.y,b.y)-.01f && top<=Math.Max(a.y,b.y)+.01f;
    }

    private static bool FontDrawOne(UILabel label,FontDrawUse use,Vector3 nativeOffset,FontDrawRecord record,BetterList<Vector3> vertices,BetterList<Vector2> uvs)
    {
        Camera camera=use.camera;
        int i=record.index;if(i<0 || i+3>=vertices.size || i+3>=uvs.size)return false;
        FontDrawWatch watch=HiDpiDrawWatches[label] as FontDrawWatch;
        if(watch==null)return false; // No valid device projection observed.
        Transform transform=label.cachedTransform;
        Vector3 local=vertices.buffer[i+3],delta=local-record.oldLeftTop+nativeOffset;
        Vector3 lt=camera.WorldToScreenPoint(transform.TransformPoint(local+nativeOffset));
        Vector3 rt=camera.WorldToScreenPoint(transform.TransformPoint(vertices.buffer[i]+nativeOffset));
        Vector3 rb=camera.WorldToScreenPoint(transform.TransformPoint(vertices.buffer[i+1]+nativeOffset));
        Vector3 lb=camera.WorldToScreenPoint(transform.TransformPoint(vertices.buffer[i+2]+nativeOffset));
        if(!FontDrawPoint(lt)||!FontDrawPoint(rt)||!FontDrawPoint(rb)||!FontDrawPoint(lb))return false;
        // Only stable, unrotated screen-space menu quads; perspective and HUD
        // retain their ordinary GDI provider, as do shadow-expanded streams.
        if(rt.x<=lt.x || lt.y<=lb.y || Math.Abs(rt.y-lt.y)>.01f || Math.Abs(rb.y-lb.y)>.01f ||
            Math.Abs(lt.x-lb.x)>.01f || Math.Abs(rt.x-rb.x)>.01f || Math.Abs(lt.z-rb.z)>.01f)
        {use.affineRejected=true;return false;}
        GlyphBitmap raw=GlyphVisualReference(record.ch,record.pixels);
        if(raw==null || raw.width<=0 || raw.height<=0)return false;
        float scale=(rt.x-lt.x)/raw.width,vertical=(lt.y-lb.y)/raw.height;
        if(!FontDrawFinite(scale)||scale<=0 || scale>16 || Math.Abs(scale-vertical)>.001f)
        {use.affineRejected=true;return false;}
        int scaleKey=(int)Math.Round(scale*1024.0);if(scaleKey<=0)return false;
        float baselineX=lt.x-raw.left*scale,baselineY=Screen.height-lt.y+raw.top*scale;
        if(!FontDrawFinite(baselineX)||!FontDrawFinite(baselineY)||Math.Abs((double)baselineX)>1048576||Math.Abs((double)baselineY)>1048576)return false;
        int qx=(int)Math.Round(baselineX*4.0),qy=(int)Math.Round(baselineY*4.0);
        int originX=(int)Math.Floor(qx/4.0),originY=(int)Math.Floor(qy/4.0);
        int phaseX=qx-originX*4,phaseY=qy-originY*4;
        int pixels=GlyphAtlasRasterSize(record.ch,record.pixels);
        string key="CIM2Draw:"+pixels+":"+(int)record.ch+":"+scaleKey+":"+phaseX+":"+phaseY;
        GlyphAtlasEntry entry=HiDpiGlyphLookup[key] as GlyphAtlasEntry;
        GlyphBitmap mask=entry==null?null:entry.bitmap;
        FontDrawRasterUse raster=null;
        if(mask==null)
        {
            raster=FontDrawRaster(key,record.ch,pixels,scaleKey,phaseX,phaseY);
            mask=raster.bitmap;
            // Packing is independent of a label's allowed box. Capacity can
            // return after atlas growth; reset/teardown clears this generation.
            if(raster.packFailedSide==HiDpiGlyphSide)
            {
                HiDpiDrawPackCachedRejects++;
                return false;
            }
        }
        if(mask==null || mask.width<=0 || mask.height<=0)return false;
        float left=originX+mask.left,right=left+mask.width;
        float top=Screen.height-originY+mask.top,bottom=top-mask.height;
        // Keep the complete mask inside its share of the row after pivot translation.
        if(!FontDrawAllowed(camera,transform,record,delta,left,bottom,right,top,local.z))
        {HiDpiDrawBoundsRejects++;return false;}
        // D3D9 samples pixels at integer centers. Align atlas texel centers
        // without changing the mask, layout bounds, advance or fractional phase.
        if(HiDpiDrawPixelOriginMode==0)
        {
            string backend=SystemInfo.graphicsDeviceVersion;
            HiDpiDrawPixelOriginMode=backend!=null && backend.StartsWith("Direct3D 9",StringComparison.OrdinalIgnoreCase)?1:2;
        }
        float pixelOrigin=HiDpiDrawPixelOriginMode==1?.5f:0f;
        Vector3 newRT=transform.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(right-pixelOrigin,top+pixelOrigin,lt.z)));
        Vector3 newRB=transform.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(right-pixelOrigin,bottom+pixelOrigin,lt.z)));
        Vector3 newLB=transform.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(left-pixelOrigin,bottom+pixelOrigin,lt.z)));
        Vector3 newLT=transform.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(left-pixelOrigin,top+pixelOrigin,lt.z)));
        if(!FontDrawPoint(newRT)||!FontDrawPoint(newRB)||!FontDrawPoint(newLB)||!FontDrawPoint(newLT))return false;
        if(entry==null)
        {
            entry=FontDrawPack(key,record.ch,pixels,mask);
            if(entry==null){raster.packFailedSide=HiDpiGlyphSide;HiDpiDrawPackFailures++;}
        }
        if(entry==null)return false;
        float u=(float)entry.x/HiDpiGlyphSide,v=(float)entry.y/HiDpiGlyphSide;
        float ur=(float)(entry.x+mask.width)/HiDpiGlyphSide,vt=(float)(entry.y+mask.height)/HiDpiGlyphSide;
        // Backend-aligned screen rect => one atlas texel per device pixel. The
        // original color stream, layout metrics and pen advancement stay intact.
        // Native UpdateGeometry calls UIGeometry.ApplyOffset after OnFill.
        // Return pre-offset coordinates so that its unchanged addition lands
        // on the device-pixel rectangle used to rasterize this mask.
        vertices.buffer[i]=newRT-nativeOffset;vertices.buffer[i+1]=newRB-nativeOffset;
        vertices.buffer[i+2]=newLB-nativeOffset;vertices.buffer[i+3]=newLT-nativeOffset;
        uvs.buffer[i]=new Vector2(ur,vt);uvs.buffer[i+1]=new Vector2(ur,v);
        uvs.buffer[i+2]=new Vector2(u,v);uvs.buffer[i+3]=new Vector2(u,vt);
        record.deviceLeft=left;record.deviceRight=right;
        record.deviceTop=(int)top;record.deviceMask=mask;
        watch.drawn=true;return true;
    }

    private static bool FontDrawPairOverlaps(FontDrawRecord a,FontDrawRecord b)
    {
        GlyphBitmap first=a.deviceMask,second=b.deviceMask;
        int left=(int)Math.Max(a.deviceLeft,b.deviceLeft);
        int right=(int)Math.Min(a.deviceRight,b.deviceRight);
        int top=Math.Min(a.deviceTop,b.deviceTop);
        int bottom=Math.Max(a.deviceTop-first.height,b.deviceTop-second.height);
        for(int y=top;y>bottom;y--)
        {
            int i=(a.deviceTop-y)*first.width+left-(int)a.deviceLeft;
            int j=(b.deviceTop-y)*second.width+left-(int)b.deviceLeft;
            for(int x=left;x<right;x++,i++,j++)
                if(first.alpha[i]!=0 && second.alpha[j]!=0)return true;
        }
        return false;
    }

    public static void FontDrawLabel(UILabel label,BetterList<Vector3> vertices,BetterList<Vector2> uvs,BetterList<Color> colors)
    {
        if(label==null)return;
        FontDrawUse use=HiDpiDrawLabels[label] as FontDrawUse;HiDpiDrawLabels.Remove(label);
        if(use==null || use.camera==null || !use.camera.orthographic || FontTextEffect(label)!=UILabel.Effect.None ||
            vertices==null || uvs==null || colors==null || vertices.size!=uvs.size || vertices.size!=colors.size)return;
        // Exact original UIWidget.UpdateGeometry order: virtual pivotOffset,
        // virtual relativeSize, component-wise multiply, then ApplyOffset.
        Vector2 pivot=label.pivotOffset,size=label.relativeSize;
        Vector3 nativeOffset=new Vector3(pivot.x*size.x,pivot.y*size.y,0);
        if(!FontDrawPoint(nativeOffset))return;
        if(vertices.size>16384 || use.glyphs.Count==0)return;
        if(HiDpiDrawSavedVertices.Length<vertices.size)
        {
            int capacity=Math.Min(16384,Math.Max(16,vertices.size*2));
            HiDpiDrawSavedVertices=new Vector3[capacity];HiDpiDrawSavedUvs=new Vector2[capacity];
        }
        Array.Copy(vertices.buffer,HiDpiDrawSavedVertices,vertices.size);
        Array.Copy(uvs.buffer,HiDpiDrawSavedUvs,uvs.size);
        bool complete=true;FontDrawRecord previous=null;float earlierRight=float.NegativeInfinity;
        foreach(FontDrawRecord item in use.glyphs)
        {
            try
            {
                if(!FontDrawOne(label,use,nativeOffset,item,vertices,uvs)){complete=false;break;}
                // Compare the exact physical pixel edges before the inverse
                // transform. Touching exclusive edges share no device pixel.
                if(item.previousDevice && previous!=null)
                {
                    if(earlierRight>item.deviceLeft || item.deviceLeft<previous.deviceLeft ||
                        (previous.deviceRight>item.deviceLeft && FontDrawPairOverlaps(previous,item)))
                    {HiDpiDrawBoundsRejects++;complete=false;break;}
                    earlierRight=Math.Max(earlierRight,previous.deviceRight);
                }
                else earlierRight=float.NegativeInfinity;
                previous=item;
            }
            catch{complete=false;break;}
        }
        if(complete)HiDpiDrawLabelsComplete++;
        else
        {
            HiDpiDrawLabelsFallback++;
            // A capacity/bounds failure must not mix source and device masks
            // in one label. Keep complete glyphs, the color stream and layout.
            Array.Copy(HiDpiDrawSavedVertices,vertices.buffer,vertices.size);
            Array.Copy(HiDpiDrawSavedUvs,uvs.buffer,uvs.size);
            FontDrawWatch watch=HiDpiDrawWatches[label] as FontDrawWatch;
            if(watch!=null)watch.drawn=false;
        }
        FontDrawWatch paint=HiDpiDrawWatches[label] as FontDrawWatch;
        if(paint!=null && (complete || use.affineRejected))
        {
            paint.paintedWorld=FontDrawWorldMatrix(label);
            paint.paintedCamera=FontDrawCameraState(use.camera,false);
            paint.affineSensitive=true;
        }
    }

    internal static void FontDrawFlush()
    {
        if(!HiDpiDrawUploadPending)return;
        HiDpiDrawUploadPending=false;GlyphUpload();
    }
    internal static void FontDrawForget(UILabel label)
    {
        HiDpiDrawWatches.Remove(label);
        HiDpiDrawLabels.Remove(label);
    }
    internal static void FontDrawApplyGrowth()
    {
        if(!HiDpiDrawGrowRequested)return;
        HiDpiDrawGrowRequested=false;
        if(HiDpiGlyphTexture==null || HiDpiGlyphSide!=1024 || SystemInfo.maxTextureSize<2048)return;
        HiDpiDrawGrowthConsumes++;
        GlyphGrow();
    }
    internal static void FontDrawReset()
    {
        // Called as part of GlyphReset, which clears the shared atlas lookup
        // and all entry metadata; device masks can then reuse capacity.
        HiDpiDrawLabels.Clear();HiDpiDrawWatches.Clear();HiDpiDrawMaskCount=0;HiDpiDrawUploadPending=false;
        HiDpiDrawPixelOriginMode=0;HiDpiDrawGrowRequested=false;
        FontDrawClearRasters();
    }
    internal static void FontDrawClear()
    {
        // Provider teardown drops pending label references. Atlas capacity is
        // retained until GlyphReset rather than silently reclaiming live UVs.
        HiDpiDrawLabels.Clear();HiDpiDrawWatches.Clear();HiDpiDrawUploadPending=false;HiDpiDrawGrowRequested=false;
        FontDrawClearRasters();
    }
}
