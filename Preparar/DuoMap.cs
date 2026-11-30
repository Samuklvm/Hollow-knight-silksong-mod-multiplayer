using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using GlobalEnums;

public sealed partial class Dupla {
    static readonly CultureInfo MapCulture = CultureInfo.InvariantCulture;
    static InventoryWideMap wideMapView;
    static void RememberWideMap(InventoryWideMap __instance) { wideMapView = __instance; }

    readonly MapPin detailPin = new MapPin(), widePin = new MapPin();
    float nextMapTick, lastMapChange;
    string mapSession, previousReport, cachedScene;
    int mapSequence;
    bool freshReport;
    GameMap cachedGameMap;
    object[] sceneInfo;
    Sprite pinSprite;
    Texture2D pinTexture;

    static class MapAPI {
        internal static readonly MethodInfo Zone = AccessTools.Method(typeof(GameMap),"GetMapZoneFromSceneName");
        internal static readonly MethodInfo Scene = AccessTools.Method(typeof(GameMap),"GetSceneInfo");
        internal static readonly MethodInfo Project = AccessTools.Method(typeof(GameMap),"GetMapPosition");
        internal static readonly MethodInfo Normalize = AccessTools.Method(typeof(GameMap),"GetPositionLocalBounds");
        internal static readonly MethodInfo WidePosition = AccessTools.Method(typeof(InventoryWideMap),"PositionIcon");
        internal static readonly FieldInfo DetailIcon = AccessTools.Field(typeof(GameMap),"compassIcon");
        internal static readonly FieldInfo WideIcon = AccessTools.Field(typeof(InventoryWideMap),"compassIcon");
    }

    sealed class MapPin {
        public GameObject obj;
        SpriteRenderer[] original;
        bool[] previous;
        public void Hide() {
            if(obj && obj.activeSelf)obj.SetActive(false);
            if(original!=null)for(int i=0;i<original.Length;i++)
                if(original[i])original[i].forceRenderingOff=previous[i];
            original=null;
        }
        public bool Prepare(Transform reference, Sprite sprite, string cloneName) {
            if(!reference || !reference.parent || !reference.parent.gameObject.activeInHierarchy){Hide();return false;}
            if(!obj || obj.transform.parent!=reference.parent){
                Hide();if(obj)UnityEngine.Object.Destroy(obj);
                obj=new GameObject("Parceiro da campanha");
                obj.transform.SetParent(reference.parent,false);
                obj.layer=reference.gameObject.layer;
                var icon=reference.GetComponentInChildren<SpriteRenderer>(true);
                var renderer=obj.AddComponent<SpriteRenderer>();renderer.sprite=sprite;
                float size=.28f;
                if(icon){
                    obj.layer=icon.gameObject.layer;renderer.sortingLayerID=icon.sortingLayerID;
                    renderer.sortingOrder=Math.Min(32767,icon.sortingOrder+2);
                    if(icon.sprite){
                        var local=reference.parent.InverseTransformVector(icon.transform.TransformVector(Vector3.up*icon.sprite.bounds.size.y));
                        if(local.magnitude>.001f)size=local.magnitude;
                    }
                }
                obj.transform.localScale=Vector3.one*size;
            }
            if(original==null){
                var legacy=reference.parent.Find(cloneName);
                if(legacy){
                    original=legacy.GetComponentsInChildren<SpriteRenderer>(true);
                    previous=new bool[original.Length];
                    for(int i=0;i<original.Length;i++){previous[i]=original[i].forceRenderingOff;original[i].forceRenderingOff=true;}
                }
            }
            obj.SetActive(true);return true;
        }
    }

    Sprite PartnerSprite(){
        if(pinSprite)return pinSprite;
        const int side=48;
        pinTexture=new Texture2D(side,side,TextureFormat.RGBA32,false);
        var pixels=new Color32[side*side];
        for(int y=0;y<side;y++)for(int x=0;x<side;x++){
            float r=(Math.Abs(x-23.5f)+Math.Abs(y-23.5f))/23f;
            if(r<=1) pixels[y*side+x]=r>.83f?new Color32(9,28,44,255):
                r>.64f || r<.22f?new Color32(224,255,255,255):new Color32(24,214,211,255);
        }
        pinTexture.SetPixels32(pixels);pinTexture.Apply(false,true);
        pinSprite=Sprite.Create(pinTexture,new Rect(0,0,side,side),new Vector2(.5f,.5f),side);
        return pinSprite;
    }

    static bool Finite(float n){return !float.IsInfinity(n) && !float.IsNaN(n);}
    static bool MapNumber(string s,out float n){return float.TryParse(s,NumberStyles.Float,MapCulture,out n)&&Finite(n);}
    string LocalReport(GameManager gm){
        var hero=HeroController.instance;
        string head=session+"|"+(++mapSequence).ToString(MapCulture);
        if(!hero || !gm.IsGameplayScene() || gm.IsInSceneTransition || gm.sceneWidth<=0 || gm.sceneHeight<=0)return head;
        var p=hero.transform.position;
        return string.Join("|",new[]{head,gm.sceneName,p.x.ToString("R",MapCulture),p.y.ToString("R",MapCulture),
            gm.sceneWidth.ToString("R",MapCulture),gm.sceneHeight.ToString("R",MapCulture)});
    }

    void HideMapPins(){detailPin.Hide();widePin.Hide();}
    void LateUpdate(){
        if(quitting)return;
        float now=Time.realtimeSinceStartup;
        if(!active || !enteredWorld || waitingWorld || paused || exiting){
            if(mapSession!=null){HideMapPins();mapSession=null;previousReport=null;freshReport=false;}
            return;
        }
        if(now<nextMapTick)return;
        nextMapTick=now+1f;
        try{
            var gm=GameManager.instance;
            if(!gm || !Partner()){HideMapPins();return;}
            if(mapSession!=session){mapSession=session;previousReport=null;freshReport=false;}
            Send("map",LocalReport(gm));
            var report=Read("map");
            // Require a new sample after joining or resuming, even if Steam cached an older one.
            if(report!=previousReport){freshReport=previousReport!=null;previousReport=report;lastMapChange=now;}
            if(!freshReport || now-lastMapChange>6 || !gm.IsGameplayScene() || gm.IsInSceneTransition || !gm.gameMap){HideMapPins();return;}
            var fields=report.Split('|');float x,y,w,h;
            if(fields.Length!=7 || fields[0]!=session || fields[2].Length==0 || !MapNumber(fields[3],out x) ||
                !MapNumber(fields[4],out y) || !MapNumber(fields[5],out w) || !MapNumber(fields[6],out h) || w<=0 || h<=0){HideMapPins();return;}
            DrawPartner(gm.gameMap,fields[2],new Vector2(x,y),new Vector2(w,h));
        }catch(Exception e){
            HideMapPins();nextMapTick=now+6;
            if(!mapErrorReported){Logger.LogWarning("Marcador do parceiro: "+e.GetBaseException().Message);mapErrorReported=true;}
        }
    }
    bool mapErrorReported;
    void DrawPartner(GameMap map,string scene,Vector2 world,Vector2 dimensions){
        if(cachedScene!=scene || cachedGameMap!=map || sceneInfo==null || !(sceneInfo[3] as GameObject)){
            cachedScene=scene;cachedGameMap=map;
            var zone=(MapZone)MapAPI.Zone.Invoke(map,new object[]{scene});
            sceneInfo=new object[]{scene,zone,null,null,Vector2.zero};
            MapAPI.Scene.Invoke(map,sceneInfo);
        }
        if(!(sceneInfo[3] as GameObject)){HideMapPins();return;}
        var position=(Vector2)MapAPI.Project.Invoke(map,new object[]{world,sceneInfo[2],sceneInfo[3],sceneInfo[4],dimensions});
        if(!Finite(position.x)||!Finite(position.y)){HideMapPins();return;}
        var source=MapAPI.DetailIcon.GetValue(map) as GameObject;
        if(detailPin.Prepare(source?source.transform:null,PartnerSprite(),"compassIconClone"))
            detailPin.obj.transform.localPosition=new Vector3(position.x,position.y,source.transform.localPosition.z);
        var region=(MapZone)sceneInfo[1];
        if(!wideMapView || !wideMapView.gameObject.activeInHierarchy ||
            !wideMapView.DefaultSelectables.Any(item=>item && item.EnumerateMapZones().Contains(region))){widePin.Hide();return;}
        var wideSource=MapAPI.WideIcon.GetValue(wideMapView) as Transform;
        if(widePin.Prepare(wideSource,pinSprite,"wideCompassIconClone")){
            var local=(Vector2)MapAPI.Normalize.Invoke(map,new object[]{position,region});
            widePin.obj.transform.localPosition=wideSource.localPosition;
            MapAPI.WidePosition.Invoke(wideMapView,new object[]{widePin.obj.transform,local,true,region});
        }
    }
    void OnDestroy(){
        MenuInput(false);StopDiagnostics();ResumeClock();ReleaseWorld();RestoreName();
        HideMapPins();
        if(detailPin.obj)Destroy(detailPin.obj);if(widePin.obj)Destroy(widePin.obj);
        if(pinSprite)Destroy(pinSprite);if(pinTexture)Destroy(pinTexture);
    }
}
