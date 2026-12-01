using System;
using System.Globalization;
using System.Collections.Generic;
using Steamworks;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using GlobalEnums;

public sealed partial class Dupla {
    static readonly CultureInfo MapCulture = CultureInfo.InvariantCulture;
    static InventoryWideMap wideMapView;
    static void RememberWideMap(InventoryWideMap __instance) { wideMapView = __instance; }

    sealed class PlayerPins{
        public readonly MapPin detailPin=new MapPin(),widePin=new MapPin();
        public float lastMapChange;
        public string previousReport,cachedScene;
        public bool freshReport;
        public GameMap cachedGameMap;
        public object[] sceneInfo;
        public void Hide(){detailPin.Hide();widePin.Hide();}
        public void DestroyPins(){
            Hide();if(detailPin.obj)UnityEngine.Object.Destroy(detailPin.obj);
            if(widePin.obj)UnityEngine.Object.Destroy(widePin.obj);
        }
    }
    readonly Dictionary<CSteamID,PlayerPins> markers=new Dictionary<CSteamID,PlayerPins>();
    float nextMapTick;
    string mapSession;
    int mapSequence;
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

    // Only a visual proxy. It has no physics, combat or progression components.
    sealed class SceneCompanion{
        public Renderer body;
        public MeshFilter mesh;
        public Renderer source;
        public Vector3 target;
        public string scene,name;
        public float sampleTime;
        public void Hide(){if(body)body.enabled=false;}
        public void Destroy(){if(body)UnityEngine.Object.Destroy(body.gameObject);}
    }
    readonly Dictionary<CSteamID,SceneCompanion> companions=new Dictionary<CSteamID,SceneCompanion>();
    HeroController visualHero;
    Renderer heroBody;
    MeshFilter heroMesh;
    float retryVisual;
    MaterialPropertyBlock heroProperties;
    bool FindHeroBody(HeroController hero,float now){
        if(hero==visualHero && heroBody)return true;
        if(hero==visualHero && now<retryVisual)return false;
        visualHero=hero;retryVisual=now+.5f;heroMesh=null;heroBody=null;
        // Prefer the hero's root. Locate the animated body on builds with a child rig.
        foreach(var renderer in hero.GetComponentsInChildren<Renderer>(true)){
            if(renderer.transform!=hero.transform && !renderer.GetComponent("tk2dSpriteAnimator") &&
               !renderer.GetComponent("tk2dSprite") && !renderer.GetComponent<Animator>())continue;
            var sprite=renderer as SpriteRenderer;
            if(sprite && sprite.sprite){heroBody=sprite;return true;}
            var mesh=renderer.GetComponent<MeshFilter>();
            if(renderer is MeshRenderer && mesh && mesh.sharedMesh){heroBody=renderer;heroMesh=mesh;return true;}
        }
        return false;
    }
    void ShowHornet(SceneCompanion view,HeroController hero){
        if(!view.body || view.source!=heroBody){
            view.Destroy();
            var obj=new GameObject("Multiplayer • "+view.name);
            obj.layer=heroBody.gameObject.layer;
            if(heroMesh){
                view.mesh=obj.AddComponent<MeshFilter>();view.body=obj.AddComponent<MeshRenderer>();
            }else{
                view.mesh=null;view.body=obj.AddComponent<SpriteRenderer>();
            }
            view.source=heroBody;view.body.enabled=false;
            Diag("INFO","avatar.visual","Visual da Hornet associado.");
        }
        if(heroMesh)view.mesh.sharedMesh=heroMesh.sharedMesh;
        else{
            var source=(SpriteRenderer)heroBody;
            var copy=(SpriteRenderer)view.body;
            if(source.sprite)copy.sprite=source.sprite;
            copy.flipX=source.flipX;copy.flipY=source.flipY;
        }
        if(view.body.sharedMaterial!=heroBody.sharedMaterial)view.body.sharedMaterial=heroBody.sharedMaterial;
        if(heroProperties==null)heroProperties=new MaterialPropertyBlock();
        heroBody.GetPropertyBlock(heroProperties);view.body.SetPropertyBlock(heroProperties);
        view.body.sortingLayerID=heroBody.sortingLayerID;view.body.sortingOrder=heroBody.sortingOrder;
        var transform=view.body.transform;
        transform.rotation=heroBody.transform.rotation;
        transform.localScale=heroBody.transform.lossyScale;
        var position=view.target+(heroBody.transform.position-hero.transform.position);
        transform.position=view.body.enabled?Vector3.Lerp(transform.position,position,1-Mathf.Exp(-12*Time.unscaledDeltaTime)):position;
        view.body.enabled=true;
    }
    bool NativeBodyReady(CSteamID member,string scene,Vector3 target){
        AvatarLabel label;
        if(!labels.TryGetValue(member,out label) || !label.partnerAvatar || !label.partnerAvatar.gameObject.activeInHierarchy)return false;
        if(avatarScene!=null && (string)avatarScene.GetValue(label.partnerAvatar)!=scene)return false;
        if((label.partnerAvatar.transform.position-target).sqrMagnitude>144f)return false;
        if(!label.body){
            label.body=label.partnerAvatar.GetComponent<SpriteRenderer>();
            if(!label.body){
                foreach(var renderer in label.partnerAvatar.GetComponentsInChildren<SpriteRenderer>(false)){
                    if(renderer.sprite && renderer.transform!=LegacyPinTransform(member,"compassIcon") &&
                       renderer.transform!=LegacyPinTransform(member,"wideCompassIcon")){label.body=renderer;break;}
                }
            }
        }
        return label.body && label.body.sprite && label.body.enabled && !label.body.forceRenderingOff && label.body.color.a>.01f && label.body.isVisible;
    }
    Transform LegacyPinTransform(CSteamID member,string field){
        var pin=LegacyPin(member,field);return pin?pin.transform:null;
    }
    void TrackCompanion(CSteamID member,string scene,float x,float y,float now){
        SceneCompanion view;
        if(!companions.TryGetValue(member,out view)){
            view=new SceneCompanion();companions.Add(member,view);
            view.name=bot!=null?"Bot":PeerName(member.ToString());
        }
        view.scene=scene;view.sampleTime=now;view.target=new Vector3(x,y,HeroController.instance.transform.position.z);
    }
    void RenderCompanions(float now){
        var gm=GameManager.instance;
        foreach(var item in companions){
            var view=item.Value;
            if(!gm || !HeroController.instance || gm.IsInSceneTransition || view.scene!=gm.sceneName ||
               now-view.sampleTime>4 || bot!=null && bot.offline || NativeBodyReady(item.Key,view.scene,view.target)){view.Hide();continue;}
            var hero=HeroController.instance;
            if(FindHeroBody(hero,now))ShowHornet(view,hero);
            else view.Hide();
        }
    }
    void DrawCompanionNames(){
        if(!active || paused || exiting || waitingWorld || !Camera.main)return;
        foreach(var view in companions.Values){
            if(!view.body || !view.body.enabled)continue;
            var point=Camera.main.WorldToViewportPoint(view.body.transform.position+Vector3.up*.94f);
            if(point.z<=0 || point.x<0 || point.x>1 || point.y<0 || point.y>1)continue;
            if(nameStyle==null)nameStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,richText=false};
            nameStyle.fontSize=Mathf.Clamp(Screen.height/57,13,23);
            var rect=new Rect(point.x*Screen.width-110,(1-point.y)*Screen.height-26,220,28);
            GUI.Label(rect,view.name,nameStyle);
        }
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
        public bool Prepare(Transform reference, Sprite sprite, GameObject legacy) {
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

    void HideMapPins(){foreach(var pins in markers.Values)pins.Hide();}
    void ClearMapPins(){foreach(var view in companions.Values)view.Destroy();companions.Clear();foreach(var pins in markers.Values)pins.DestroyPins();markers.Clear();}
    GameObject LegacyPin(CSteamID member,string field){
        AvatarLabel label;if(!labels.TryGetValue(member,out label) || !label.partnerAvatar)return null;
        var f=AccessTools.Field(label.partnerAvatar.GetType(),field);
        return f==null?null:f.GetValue(label.partnerAvatar) as GameObject;
    }
    void LateUpdate(){
        if(quitting)return;
        float now=Time.realtimeSinceStartup;
        if(!active || !enteredWorld || waitingWorld || paused || exiting){
            if(mapSession!=null){ClearMapPins();mapSession=null;}
            return;
        }
        RenderCompanions(now);
        if(now<nextMapTick)return;
        nextMapTick=now+1f;
        try{
            var gm=GameManager.instance;
            if(!gm || !Partner()){foreach(var view in companions.Values){view.Hide();view.sampleTime=-100;}HideMapPins();return;}
            if(mapSession!=session){ClearMapPins();mapSession=session;}
            Send("map",LocalReport(gm));
            foreach(var member in others){
                PlayerPins pins;if(!markers.TryGetValue(member,out pins))markers[member]=pins=new PlayerPins();
                UpdatePlayerPin(member,pins,gm,now);
            }
        }catch(Exception e){
            HideMapPins();nextMapTick=now+6;
            if(!mapErrorReported){Logger.LogWarning("Marcador do parceiro: "+e.GetBaseException().Message);mapErrorReported=true;}
        }
    }
    void UpdatePlayerPin(CSteamID member,PlayerPins pins,GameManager gm,float now){
            var report=Read(member,"map");
            // Require a new sample after joining or resuming, even if Steam cached an older one.
            if(report!=pins.previousReport){pins.freshReport=pins.previousReport!=null;pins.previousReport=report;pins.lastMapChange=now;}
            if(!pins.freshReport || now-pins.lastMapChange>6 || !gm.IsGameplayScene() || gm.IsInSceneTransition){pins.Hide();return;}
            var fields=report.Split('|');float x,y,w,h;
            if(fields.Length!=7 || fields[0]!=session || fields[2].Length==0 || !MapNumber(fields[3],out x) ||
                !MapNumber(fields[4],out y) || !MapNumber(fields[5],out w) || !MapNumber(fields[6],out h) || w<=0 || h<=0){pins.Hide();return;}
            if(fields[2]==gm.sceneName && HeroController.instance)
                TrackCompanion(member,fields[2],x,y,pins.lastMapChange);
            else{
                SceneCompanion old;
                if(companions.TryGetValue(member,out old)){old.Hide();old.scene=fields[2];}
            }
            if(!gm.gameMap){pins.Hide();return;}
            DrawPartner(member,pins,gm.gameMap,fields[2],new Vector2(x,y),new Vector2(w,h));
    }
    bool mapErrorReported;
    void DrawPartner(CSteamID member,PlayerPins pins,GameMap map,string scene,Vector2 world,Vector2 dimensions){
        if(pins.cachedScene!=scene || pins.cachedGameMap!=map || pins.sceneInfo==null || !(pins.sceneInfo[3] as GameObject)){
            pins.cachedScene=scene;pins.cachedGameMap=map;
            var zone=(MapZone)MapAPI.Zone.Invoke(map,new object[]{scene});
            pins.sceneInfo=new object[]{scene,zone,null,null,Vector2.zero};
            MapAPI.Scene.Invoke(map,pins.sceneInfo);
        }
        if(!(pins.sceneInfo[3] as GameObject)){pins.Hide();return;}
        var position=(Vector2)MapAPI.Project.Invoke(map,new object[]{world,pins.sceneInfo[2],pins.sceneInfo[3],pins.sceneInfo[4],dimensions});
        if(!Finite(position.x)||!Finite(position.y)){pins.Hide();return;}
        var source=MapAPI.DetailIcon.GetValue(map) as GameObject;
        if(pins.detailPin.Prepare(source?source.transform:null,PartnerSprite(),LegacyPin(member,"compassIcon")))
            pins.detailPin.obj.transform.localPosition=new Vector3(position.x,position.y,source.transform.localPosition.z);
        var region=(MapZone)pins.sceneInfo[1];
        if(!wideMapView || !wideMapView.gameObject.activeInHierarchy ||
            !wideMapView.DefaultSelectables.Any(item=>item && item.EnumerateMapZones().Contains(region))){pins.widePin.Hide();return;}
        var wideSource=MapAPI.WideIcon.GetValue(wideMapView) as Transform;
        if(pins.widePin.Prepare(wideSource,pinSprite,LegacyPin(member,"wideCompassIcon"))){
            var local=(Vector2)MapAPI.Normalize.Invoke(map,new object[]{position,region});
            pins.widePin.obj.transform.localPosition=wideSource.localPosition;
            MapAPI.WidePosition.Invoke(wideMapView,new object[]{pins.widePin.obj.transform,local,true,region});
        }
    }
    void OnDestroy(){
        MenuInput(false);StopDiagnostics();ResumeClock();ReleaseWorld();RestoreName();
        ClearMapPins();

        if(pinSprite)Destroy(pinSprite);if(pinTexture)Destroy(pinTexture);
    }
}
