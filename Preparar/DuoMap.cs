using System;
using System.Globalization;
using System.Text;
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
        public float facing=1;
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
        // Copia a pose local, mas vira o corpo para o lado que o parceiro está olhando.
        float mirror=(hero.transform.localScale.x<0?-1f:1f)==view.facing?1f:-1f;
        var scale=heroBody.transform.lossyScale;scale.x*=mirror;transform.localScale=scale;
        var offset=heroBody.transform.position-hero.transform.position;offset.x*=mirror;
        var position=view.target+offset;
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
    void TrackCompanion(CSteamID member,string scene,float x,float y,float facing,float now){
        SceneCompanion view;
        if(!companions.TryGetValue(member,out view)){
            view=new SceneCompanion();companions.Add(member,view);
            view.name=bot!=null?"Bot":PeerName(member.ToString());
        }
        view.scene=scene;view.sampleTime=now;view.facing=facing;view.target=new Vector3(x,y,HeroController.instance.transform.position.z);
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
            gm.sceneWidth.ToString("R",MapCulture),gm.sceneHeight.ToString("R",MapCulture),hero.transform.localScale.x<0?"-1":"1"});
    }

    void HideMapPins(){foreach(var pins in markers.Values)pins.Hide();}
    void ClearMapPins(){pings.Clear();seenPings.Clear();panelLines.Clear();foreach(var view in companions.Values)view.Destroy();companions.Clear();foreach(var pins in markers.Values)pins.DestroyPins();markers.Clear();}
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
        nextMapTick=now+.5f;
        try{
            var gm=GameManager.instance;
            if(!gm || !Partner()){foreach(var view in companions.Values){view.Hide();view.sampleTime=-100;}HideMapPins();return;}
            if(mapSession!=session){ClearMapPins();mapSession=session;}
            Send("map",LocalReport(gm));
            ReceivePings(now);ReceiveSkipVotes();RefreshPanel();
            SyncEnemies(now);TickFights(now);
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
            if(fields.Length<7 || fields.Length>8 || fields[0]!=session || fields[2].Length==0 || !MapNumber(fields[3],out x) ||
                !MapNumber(fields[4],out y) || !MapNumber(fields[5],out w) || !MapNumber(fields[6],out h) || w<=0 || h<=0){pins.Hide();return;}
            if(fields[2]==gm.sceneName && HeroController.instance)
                TrackCompanion(member,fields[2],x,y,fields.Length==8 && fields[7]=="-1"?-1f:1f,pins.lastMapChange);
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
    // ── Sinal, Reunir e painel do grupo ─────────────────────────────────────
    // Tudo viaja pelo mesmo lobby data da campanha: "ping" = sessão|seq|cena|x|y.
    BepInEx.Configuration.ConfigEntry<KeyCode> pingKey,gatherKey,panelKey;
    BepInEx.Configuration.ConfigEntry<bool> allowGather;
    void BindShortcuts(){
        pingKey=Config.Bind("Atalhos","Sinal",KeyCode.G,"Marca sua posição para o grupo.");
        gatherKey=Config.Bind("Atalhos","Reunir",KeyCode.H,"Leva você até o parceiro mais próximo na mesma área.");
        panelKey=Config.Bind("Atalhos","Painel do grupo",KeyCode.F7,"Mostra ou esconde o painel do grupo.");
        allowGather=Config.Bind("Campanha","Permitir reunir",true,"Desative para jogar sem o atalho de reunir.");
    }
    sealed class PingMark{public string owner,scene;public Vector2 at;public float since;}
    readonly List<PingMark> pings=new List<PingMark>();
    readonly Dictionary<CSteamID,string> seenPings=new Dictionary<CSteamID,string>();
    readonly Dictionary<CSteamID,string> panelLines=new Dictionary<CSteamID,string>();
    readonly Dictionary<string,string> areaNames=new Dictionary<string,string>();
    int pingSequence;float nextPingAllowed,nextGather;bool showPanel=true;
    const float PingSeconds=7f,GatherCooldown=20f;
    GUIStyle panelStyle;
    // Rigidbody2D fica em UnityEngine.Physics2DModule, fora das referências fixas do atualizador. Acesso só por reflexão.
    static readonly Type BodyType=AccessTools.TypeByName("UnityEngine.Rigidbody2D");
    static readonly PropertyInfo BodySpeed=BodyType==null?null:(AccessTools.Property(BodyType,"linearVelocity")??AccessTools.Property(BodyType,"velocity"));

    bool InWorld(){
        var gm=GameManager.instance;
        return active && enteredWorld && !waitingWorld && !paused && !exiting && gm && HeroController.instance && gm.IsGameplayScene() && !gm.IsInSceneTransition;
    }
    void UpdatePresenceKeys(float now){
        if(!active || !enteredWorld || exiting)return;
        if(panelKey!=null && Input.GetKeyDown(panelKey.Value))showPanel=!showPanel;
        if(!InWorld())return;
        if(pingKey!=null && Input.GetKeyDown(pingKey.Value) && now>=nextPingAllowed)SendPing(now);
        if(gatherKey!=null && Input.GetKeyDown(gatherKey.Value))Gather(now);
    }
    void SendPing(float now){
        nextPingAllowed=now+1.5f;
        var gm=GameManager.instance;var p=HeroController.instance.transform.position;
        Send("ping",String.Join("|",new[]{session,(++pingSequence).ToString(MapCulture),gm.sceneName,p.x.ToString("R",MapCulture),p.y.ToString("R",MapCulture)}));
        AddPing(L("Você"),gm.sceneName,new Vector2(p.x,p.y),now);
    }
    void AddPing(string owner,string scene,Vector2 at,float now){
        pings.RemoveAll(mark=>mark.owner==owner);
        pings.Add(new PingMark{owner=owner,scene=scene,at=at,since=now});
        if(pings.Count>6)pings.RemoveAt(0);
    }
    void ReceivePings(float now){
        foreach(var member in others){
            string value=Read(member,"ping"),old;
            bool known=seenPings.TryGetValue(member,out old);seenPings[member]=value;
            if(!known || value==old)continue; // o primeiro valor lido é só o que já estava guardado na sala
            var f=value.Split('|');float x,y;
            if(f.Length!=5 || f[0]!=session || f[2].Length==0 || !MapNumber(f[3],out x) || !MapNumber(f[4],out y))continue;
            string name=bot!=null?"Bot":PeerName(member.ToString());
            AddPing(name,f[2],new Vector2(x,y),now);
            var gm=GameManager.instance;
            Tell(gm && f[2]==gm.sceneName?String.Format(L("{0} marcou um ponto"),name):String.Format(L("{0} marcou um ponto em {1}"),name,AreaName(f[2])));
        }
    }
    void Gather(float now){
        if(!allowGather.Value){Tell("Reunir está desativado nas opções.");return;}
        if(now<nextGather){Tell(String.Format(L("Reunir disponível em {0} s"),Mathf.CeilToInt(nextGather-now)));return;}
        var gm=GameManager.instance;var hero=HeroController.instance;SceneCompanion best=null;
        foreach(var view in companions.Values){
            if(view.scene!=gm.sceneName || now-view.sampleTime>3)continue;
            if(best==null || (view.target-hero.transform.position).sqrMagnitude<(best.target-hero.transform.position).sqrMagnitude)best=view;
        }
        if(best==null){Tell("Nenhum parceiro nesta área");return;}
        nextGather=now+GatherCooldown;
        var body=BodyType==null?null:hero.GetComponent(BodyType);
        if(body && BodySpeed!=null && BodySpeed.CanWrite)BodySpeed.SetValue(body,Vector2.zero,null);
        hero.transform.position=new Vector3(best.target.x,best.target.y,hero.transform.position.z);
        Diag("INFO","grupo.reunir","Jogador reunido ao parceiro.");
        Tell(String.Format(L("Reunido com {0}"),best.name));
    }
    string AreaName(string scene){
        var gm=GameManager.instance;
        if(gm && scene==gm.sceneName)return L("Nesta área");
        string name;if(areaNames.TryGetValue(scene,out name))return name;
        try{
            if(gm && gm.gameMap && MapAPI.Zone!=null){
                string zone=Convert.ToString(MapAPI.Zone.Invoke(gm.gameMap,new object[]{scene}));
                if(!String.IsNullOrEmpty(zone) && zone!="NONE"){
                    name=MapCulture.TextInfo.ToTitleCase(zone.Replace('_',' ').ToLowerInvariant());
                    areaNames[scene]=name;return name;
                }
            }
        }catch(Exception){}
        return scene;
    }
    void RefreshPanel(){
        panelLines.Clear();
        foreach(var id in others){
            var f=Read(id,"map").Split('|');
            string area=f.Length>=3 && f[0]==session && f[2]!=""?"  ·  "+AreaName(f[2]):"";
            panelLines[id]=(bot!=null?"Bot":PeerName(id.ToString()))+area;
        }
    }
    GUIStyle NameStyle(){
        if(nameStyle==null)nameStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,richText=false};
        nameStyle.fontSize=Mathf.Clamp(Screen.height/57,13,23);return nameStyle;
    }
    void DrawGroupPanel(){
        if(!showPanel || !active || !enteredWorld || waitingWorld || paused || exiting || panelLines.Count==0)return;
        float now=Time.realtimeSinceStartup;Rect safe=Screen.safeArea;
        if(panelStyle==null)panelStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleLeft,richText=false,clipping=TextClipping.Clip};
        panelStyle.font=campaignFont?campaignFont:GUI.skin.font;
        panelStyle.fontSize=Mathf.Clamp(Screen.height/62,12,20);
        float line=panelStyle.fontSize+10,w=Mathf.Min(340,safe.width*.3f);
        float x=safe.xMax-w-12,y=Screen.height-safe.yMax+12;
        if(BotControlsVisible())y+=2*Mathf.Clamp(safe.height*.052f,32,50)+16;
        var old=GUI.color;
        GUI.color=new Color(.028f,.035f,.065f,.72f);
        GUI.DrawTexture(new Rect(x,y,w,line*panelLines.Count+8),Texture2D.whiteTexture);
        int i=0;
        foreach(var item in panelLines){
            float last,age=pulseTimes.TryGetValue(item.Key,out last)?now-last:99;
            // Ponto de sinal: verde = pulso recente, amarelo = atrasando, vermelho = quase caindo.
            GUI.color=age<4?new Color(.45f,.9f,.62f):age<9?new Color(.95f,.8f,.35f):new Color(.95f,.4f,.35f);
            var row=new Rect(x+10,y+4+i*line,w-20,line);
            GUI.DrawTexture(new Rect(row.x,row.y+line/2-4,8,8),Texture2D.whiteTexture);
            GUI.color=old;
            GUI.Label(new Rect(row.x+16,row.y,row.width-16,row.height),item.Value,panelStyle);
            i++;
        }
        GUI.color=old;
    }
    void DrawPings(){
        if(pings.Count==0)return;
        float now=Time.realtimeSinceStartup;pings.RemoveAll(mark=>now-mark.since>PingSeconds);
        var cam=Camera.main;
        if(pings.Count==0 || !InWorld() || !cam || !PartnerSprite())return;
        var gm=GameManager.instance;float z=HeroController.instance.transform.position.z;
        var style=NameStyle();var old=GUI.color;
        foreach(var p in pings){
            if(p.scene!=gm.sceneName)continue;
            var v=cam.WorldToViewportPoint(new Vector3(p.at.x,p.at.y,z));
            float sx=v.x*Screen.width,sy=(1-v.y)*Screen.height;
            bool onScreen=v.z>0 && v.x>=0 && v.x<=1 && v.y>=0 && v.y<=1;
            if(!onScreen){
                // Fora da tela: o losango gruda na borda apontando a direção do sinal.
                if(v.z<=0){sx=Screen.width-sx;sy=Screen.height-sy;}
                sx=Mathf.Clamp(sx,40,Screen.width-40);sy=Mathf.Clamp(sy,40,Screen.height-40);
            }
            float t=now-p.since,fade=Mathf.Clamp01((PingSeconds-t)/1.2f);
            float size=(onScreen?34f:26f)*(1+.18f*Mathf.Sin(t*7f));
            float ring=(t*1.3f)%1f,big=size*(1+ring*1.8f);
            GUI.color=new Color(.55f,1f,.98f,(1-ring)*.55f*fade);
            GUI.DrawTexture(new Rect(sx-big/2,sy-big/2,big,big),pinTexture);
            GUI.color=new Color(1,1,1,fade);
            GUI.DrawTexture(new Rect(sx-size/2,sy-size/2,size,size),pinTexture);
            GUI.Label(new Rect(sx-120,sy+size/2,240,28),p.owner,style);
        }
        GUI.color=old;
    }

    // ── Inimigos compartilhados ─────────────────────────────────────────────
    // Cada PC publica "foe" = sessão|cena|mortos|dano, com o dano TOTAL que já causou em cada inimigo.
    // Os outros aplicam só a diferença, então perder uma leitura não duplica nem perde dano.
    static readonly FieldInfo EnemyHp=AccessTools.Field(typeof(HealthManager),"hp");
    static readonly MethodInfo EnemyDead=AccessTools.Method(typeof(HealthManager),"GetIsDead");
    static readonly MethodInfo EnemyDie=typeof(HealthManager).GetMethods(F).FirstOrDefault(m=>m.Name=="Die" && m.GetParameters().Length==3);
    readonly Dictionary<HealthManager,string> enemyIds=new Dictionary<HealthManager,string>();
    readonly Dictionary<string,HealthManager> enemiesById=new Dictionary<string,HealthManager>();
    readonly Dictionary<string,int> dealt=new Dictionary<string,int>();
    readonly Dictionary<string,int> appliedDamage=new Dictionary<string,int>();
    readonly HashSet<string> kills=new HashSet<string>();
    string foeScene="";float refreshEnemies;bool applyingRemote;
    bool EnemySyncLive(){return active && enteredWorld && !waitingWorld && !exiting && bot==null && others.Length>0;}
    string EnemyId(HealthManager hm){
        string id;if(enemyIds.TryGetValue(hm,out id))return id;
        string path="";for(Transform t=hm.transform;t!=null;t=t.parent)path="/"+t.name+(t.parent?"["+t.GetSiblingIndex()+"]":"")+path;
        id=Hash(path).Substring(0,12);enemyIds[hm]=id;enemiesById[id]=hm;return id;
    }
    static bool IsDead(HealthManager hm){return EnemyDead!=null && (bool)EnemyDead.Invoke(hm,null);}
    static int Hp(HealthManager hm){return EnemyHp==null?0:(int)EnemyHp.GetValue(hm);}
    static void HitBefore(HealthManager __instance,out int __state){__state=Hp(__instance);}
    static void HitAfter(HealthManager __instance,int __state){
        if(d==null || d.applyingRemote || !d.EnemySyncLive())return;
        int delta=__state-Hp(__instance);if(delta<=0)return;
        string id=d.EnemyId(__instance);int total;d.dealt.TryGetValue(id,out total);d.dealt[id]=total+delta;
    }
    static void EnemyDied(HealthManager __instance){
        if(d==null || d.applyingRemote || !d.EnemySyncLive())return;
        d.kills.Add(d.EnemyId(__instance));
    }
    void InstallEnemies(Harmony h){
        Hook(h,typeof(HealthManager),"TakeDamage","HitBefore","HitAfter");
        Hook(h,typeof(HealthManager),"Die",null,"EnemyDied");
        Hook(h,typeof(BattleScene),"LockInBattle","HoldBattle",null);
        Hook(h,typeof(BattleScene),"StartBattle","HoldBattle",null);
        var title=AccessTools.TypeByName("HutongGames.PlayMaker.Actions.DisplayBossTitle");
        if(title!=null)Hook(h,title,"OnEnter",null,"BossTitleShown");
    }
    void ResetEnemies(string scene){
        foeScene=scene;enemyIds.Clear();enemiesById.Clear();dealt.Clear();appliedDamage.Clear();kills.Clear();refreshEnemies=0;
    }
    void SyncEnemies(float now){
        var gm=GameManager.instance;
        if(!EnemySyncLive() || !gm || !gm.IsGameplayScene() || gm.IsInSceneTransition)return;
        if(gm.sceneName!=foeScene)ResetEnemies(gm.sceneName);
        // Publica o que este PC fez.
        var text=new StringBuilder(session+"|"+foeScene+"|");
        text.Append(String.Join(",",kills.Take(80).ToArray())).Append('|');
        text.Append(String.Join(",",dealt.Take(120).Select(x=>x.Key+"="+x.Value).ToArray()));
        Send("foe",text.ToString());
        // Aplica o que os outros fizeram nesta mesma cena.
        if(now>=refreshEnemies){
            refreshEnemies=now+2;
            foreach(var hm in UnityEngine.Object.FindObjectsByType<HealthManager>(FindObjectsSortMode.None))if(hm && hm.gameObject.scene.name==foeScene)EnemyId(hm);
        }
        foreach(var sender in others){
            var f=Read(sender,"foe").Split('|');
            if(f.Length!=4 || f[0]!=session || f[1]!=foeScene)continue;
            foreach(var pair in f[3].Split(',')){
                int cut=pair.IndexOf('=');int total;if(cut<=0 || !Int32.TryParse(pair.Substring(cut+1),out total))continue;
                string id=pair.Substring(0,cut),key=sender.m_SteamID+"/"+id;int done;appliedDamage.TryGetValue(key,out done);
                HealthManager hm;if(total<=done || !enemiesById.TryGetValue(id,out hm) || !hm || IsDead(hm) || EnemyHp==null)continue;
                appliedDamage[key]=total;
                EnemyHp.SetValue(hm,Math.Max(1,Hp(hm)-(total-done)));
            }
            foreach(var id in f[2].Split(',')){
                HealthManager hm;if(id.Length==0 || !enemiesById.TryGetValue(id,out hm) || !hm || !hm.gameObject.activeInHierarchy || IsDead(hm) || EnemyDie==null)continue;
                var p=EnemyDie.GetParameters();
                applyingRemote=true;
                try{EnemyDie.Invoke(hm,new object[]{null,Activator.CreateInstance(p[1].ParameterType),true});}
                catch(Exception e){Diag("AVISO","inimigo.falha",e.GetBaseException().Message);}
                finally{applyingRemote=false;}
            }
        }
    }

    // ── Lutas só começam com o grupo inteiro na cena ───────────────────────
    sealed class HeldBattle{public BattleScene arena;public MethodBase method;}
    readonly List<HeldBattle> heldBattles=new List<HeldBattle>();
    bool releasingBattles,bossHolding;float bossScale=1,nextFightNotice;
    bool WholeGroupHere(string scene){return InScene(scene).Length>=others.Length;}
    bool FightWaitLive(){return active && enteredWorld && !waitingWorld && !exiting && others.Length>0;}
    static bool HoldBattle(BattleScene __instance,MethodBase __originalMethod){
        if(d==null || d.releasingBattles || !d.FightWaitLive() || d.gateSkip || d.WholeGroupHere(__instance.gameObject.scene.name))return true;
        if(!d.heldBattles.Any(x=>x.arena==__instance && x.method==__originalMethod)){
            if(d.heldBattles.Count==0 && !d.bossHolding)d.FightHoldStarted();
            d.heldBattles.Add(new HeldBattle{arena=__instance,method=__originalMethod});
        }
        return false;
    }
    // Chefes controlados por FSM: quando o nome do chefe aparece, o jogo congela para este jogador até o grupo chegar.
    static void BossTitleShown(){
        var gm=GameManager.instance;
        if(d==null || d.bossHolding || !d.FightWaitLive() || d.gateSkip || !gm || d.WholeGroupHere(gm.sceneName))return;
        if(d.heldBattles.Count==0)d.FightHoldStarted();
        d.bossHolding=true;if(Time.timeScale>0){d.bossScale=Time.timeScale;Time.timeScale=0;}
    }
    void FightHoldStarted(){
        if(gatesWaiting==0){gateSince=Time.realtimeSinceStartup;gateSkip=false;}
        nextFightNotice=0;Diag("INFO","luta.espera","Luta aguardando o grupo.");
    }
    void ReleaseBossHold(){if(bossHolding && Time.timeScale==0)Time.timeScale=bossScale;bossHolding=false;}
    void ReleaseFights(){
        ReleaseBossHold();
        var held=heldBattles.ToArray();heldBattles.Clear();
        releasingBattles=true;
        try{foreach(var item in held)if(item.arena)try{item.method.Invoke(item.arena,null);}catch(Exception e){Diag("AVISO","luta.falha",e.GetBaseException().Message);}}
        finally{releasingBattles=false;}
        if(gatesWaiting==0)gateSkip=false;
    }
    bool FightWaiting(){return heldBattles.Count>0 || bossHolding;}
    void TickFights(float now){
        if(!FightWaiting())return;
        heldBattles.RemoveAll(x=>!x.arena);
        var gm=GameManager.instance;
        if(!FightWaitLive() || !gm){ReleaseBossHold();heldBattles.Clear();return;}
        if(!bossHolding && heldBattles.Count==0)return;
        if(paused)return;
        int here=InScene(gm.sceneName).Length+1,total=others.Length+1;
        if(here>=total || gateSkip){Diag("INFO","luta.inicio","presentes="+here+"/"+total+" manual="+gateSkip);ReleaseFights();Tell("Todos chegaram. Que comece a luta!");return;}
        if(now>=nextFightNotice){nextFightNotice=now+3;Tell(String.Format(L("Aguardando o grupo para a luta: {0}/{1}"),here,total));}
    }

    void OnDestroy(){
        MenuInput(false);StopDiagnostics();ResumeClock();ReleaseWorld();ReleaseBossHold();RestoreName();
        ClearMapPins();

        if(pinSprite)Destroy(pinSprite);if(pinTexture)Destroy(pinTexture);
    }
}
