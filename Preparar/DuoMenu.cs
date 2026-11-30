using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using BepInEx;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;

public sealed partial class Dupla {
    GameObject entry;
    MenuButton startRow;
    Text modelText,profileTitle;
    string originalTitle;
    bool duoPage,openingDuoSlots,wantedNew;
    int focusedSlot=-1;
    float menuTick;
    readonly Dictionary<SaveSlotButton,Text> captions=new Dictionary<SaveSlotButton,Text>();
    readonly Dictionary<int,string> displayedBindings=new Dictionary<int,string>();
    readonly Dictionary<Text,string> originalEmpty=new Dictionary<Text,string>();
    static void ProfileMenuOpening(){
        if(!d.openingDuoSlots){d.LeavePage();d.wantedNew=false;d.focusedSlot=-1;}
    }
    readonly Dictionary<string,string> names=new Dictionary<string,string>();
    void RememberPartner(){
        try{
            var p=Path.Combine(Path.GetDirectoryName(LockPath(slot)),"steam-"+peer.m_SteamID+".name");
            string name=SteamFriends.GetFriendPersonaName(peer);
            if(!String.IsNullOrWhiteSpace(name)){names[peer.ToString()]=name;File.WriteAllText(p,name);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string PeerName(string number){
        string result;if(names.TryGetValue(number,out result))return result;
        var path=Path.Combine(Path.GetDirectoryName(LockPath(0)),"steam-"+number+".name");
        try{if(File.Exists(path)){result=File.ReadAllText(path);names[number]=result;return result;}}catch(IOException){}catch(UnauthorizedAccessException){}
        ulong id;if(UInt64.TryParse(number,out id)){try{result=SteamFriends.GetFriendPersonaName(new CSteamID(id));if(!String.IsNullOrWhiteSpace(result)&&result!="[unknown]")return result;}catch(InvalidOperationException){}}
        return "Steam "+number;
    }
    MenuButton CopyRow(Transform parent,string caption,Action activate){
        var copy=UnityEngine.Object.Instantiate(startRow,parent,false);
        copy.name="Dupla • "+caption;
        foreach(var loc in copy.GetComponentsInChildren<AutoLocalizeTextUI>(true))loc.enabled=false;
        foreach(var trigger in copy.GetComponentsInChildren<EventTrigger>(true))trigger.triggers.Clear();
        foreach(var label in copy.GetComponentsInChildren<Text>(true))if(label.text==modelText.text || label==copy.GetComponentInChildren<Text>(true))label.text=caption;
        copy.OnSubmitPressed=new UnityEngine.Events.UnityEvent();
        copy.OnSubmitPressed.AddListener(delegate{activate();});
        return copy;
    }
    void InsertEntry(){
        var parent=startRow.transform.parent;var start=(RectTransform)startRow.transform;
        var rows=parent.GetComponentsInChildren<MenuButton>(true).Where(b=>b.transform.parent==parent && b!=startRow).ToArray();
        var below=rows.Where(b=>((RectTransform)b.transform).localPosition.y<start.localPosition.y-1)
                      .OrderByDescending(b=>b.transform.localPosition.y).FirstOrDefault();
        var next=startRow.navigation.selectOnDown;
        var button=CopyRow(parent,"Campanhas em dupla",OpenMenu);entry=button.gameObject;
        entry.transform.SetSiblingIndex(start.GetSiblingIndex()+1);
        var layout=parent.GetComponent<LayoutGroup>();var r=(RectTransform)entry.transform;
        if(layout && layout.isActiveAndEnabled)LayoutRebuilder.MarkLayoutForRebuild((RectTransform)parent);
        else {
            float spacing=below?start.localPosition.y-below.transform.localPosition.y:Mathf.Max(44,start.rect.height);
            foreach(var row in rows)if(row.transform.localPosition.y<start.localPosition.y-1){
                var pos=(RectTransform)row.transform;pos.anchoredPosition-=Vector2.up*spacing;
            }
            r.anchoredPosition=start.anchoredPosition-Vector2.up*spacing;
        }
        if(startRow.navigation.mode==Navigation.Mode.Explicit){
            var a=startRow.navigation;var n=button.navigation;n.selectOnUp=startRow;n.selectOnDown=next?next:below;
            button.navigation=n;a.selectOnDown=button;startRow.navigation=a;
            if(n.selectOnDown){var down=n.selectOnDown.navigation;down.selectOnUp=button;n.selectOnDown.navigation=down;}
        }
    }
    void OpenMenu(){
        LeavePage();PrepareCatalogue();
        duoPage=true;wantedNew=true;focusedSlot=-1;openingDuoSlots=true;
        try{LoadCards(false);UIManager.instance.UIGoToProfileMenu();}finally{openingDuoSlots=false;}
    }
    void LeavePage(){
        bool restore=duoPage;duoPage=false;
        if(pager){pager.SetActive(false);Destroy(pager);pager=null;}
        if(restore && GameManager.instance && UIManager.instance)LoadCards(false);
        if(profileTitle && profileTitle.text=="Campanhas em dupla")profileTitle.text=originalTitle;
        profileTitle=null;
        foreach(var item in originalEmpty)if(item.Key)item.Key.text=item.Value;
        originalEmpty.Clear();
        foreach(var caption in captions.Values)if(caption){var band=caption.transform.parent.gameObject;band.SetActive(false);Destroy(band);}
        captions.Clear();displayedBindings.Clear();
    }
    static void ReturnFromProfiles(){d.LeavePage();d.wantedNew=false;d.focusedSlot=-1;}
    void TickMenu(float now){
        if(now<menuTick)return;menuTick=now+.3f;
        var ui=UIManager.instance;
        if(!ui || active || SceneManager.GetActiveScene().name!="Menu_Title"){if(duoPage)LeavePage();return;}
        if(duoPage && ui.saveProfileScreen && ui.saveProfileScreen.gameObject.activeInHierarchy &&
            ui.saveProfileScreen.alpha>.05f){UpdateProfiles(ui);return;}
        if(!entry && ui.mainMenuButtons && ui.mainMenuButtons.startButton && ui.mainMenuButtons.startButton.gameObject.activeInHierarchy){
            startRow=ui.mainMenuButtons.startButton;modelText=startRow.GetComponentInChildren<Text>(true);
            if(modelText)InsertEntry();
        }
    }
    string PartnerOnCard(string tag){
        var halves=tag.Split('.');if(halves.Length!=2 || !Id(halves[1]))return "Vínculo indisponível";
        var ids=halves[0].Split('-');if(ids.Length!=2)return "Vínculo indisponível";
        string me=self.ToString();
        try{if(SteamUser.BLoggedOn())me=SteamUser.GetSteamID().ToString();}catch(InvalidOperationException){}
        return ids[0]==me?PeerName(ids[1]):ids[1]==me?PeerName(ids[0]):PeerName(ids[0])+" + "+PeerName(ids[1]);
    }
    Text CardCaption(SaveSlotButton card){
        Text text;if(captions.TryGetValue(card,out text) && text)return text;
        // Place the partner name between the inventory and location panels.
        var band=new GameObject("Dupla • parceiro",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
        var r=(RectTransform)band.transform;r.SetParent(card.transform,false);
        r.anchorMin=new Vector2(.08f,.39f);r.anchorMax=new Vector2(.92f,.51f);r.offsetMin=r.offsetMax=Vector2.zero;
        var shade=band.GetComponent<Image>();shade.raycastTarget=false;shade.color=new Color(.02f,.025f,.04f,.32f);
        var child=new GameObject("Nome",typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));var label=(RectTransform)child.transform;
        label.SetParent(r,false);label.anchorMin=Vector2.zero;label.anchorMax=Vector2.one;label.offsetMin=new Vector2(5,1);label.offsetMax=new Vector2(-5,-1);
        text=child.GetComponent<Text>();text.font=modelText.font;text.fontStyle=modelText.fontStyle;text.material=modelText.material;
        text.alignment=TextAnchor.MiddleCenter;text.supportRichText=false;text.raycastTarget=false;text.resizeTextForBestFit=true;
        text.resizeTextMinSize=10;text.resizeTextMaxSize=Mathf.Clamp(modelText.fontSize-4,16,23);text.fontSize=text.resizeTextMaxSize;
        captions[card]=text;return text;
    }
    void UpdateProfiles(UIManager ui){
        if(!profileTitle && ui.saveProfileTitle){
            profileTitle=ui.saveProfileTitle.GetComponentInChildren<Text>(true);
            if(profileTitle)originalTitle=profileTitle.text;
        }
        if(profileTitle && profileTitle.text!="Campanhas em dupla")profileTitle.text="Campanhas em dupla";
        ShowPager(ui);bool together=IdentitySafe();string pairHere=together?Pair():"";
        foreach(var card in ui.saveProfileScreen.GetComponentsInChildren<SaveSlotButton>(false)){
            string tag;int index=card.SaveSlotIndex;string state=card.saveFileState.ToString();
            if(!displayedBindings.TryGetValue(index,out tag)){tag=Binding(index);displayedBindings[index]=tag;}
            int ordinal=catalogue.IndexOf(index)+1;
            if(card.slotNumberText && ordinal>0){
                var number=card.slotNumberText.GetComponentInChildren<Text>(true);
                if(number){if(!originalEmpty.ContainsKey(number))originalEmpty[number]=number.text;number.text=ordinal+".";}
            }
            bool empty=state=="Empty";
            if(card.newGameText && empty){
                var native=card.newGameText.GetComponentInChildren<Text>(true);
                if(native){
                    if(!originalEmpty.ContainsKey(native))originalEmpty[native]=native.text;
                    string caption=tag!=""?"Campanha vinculada":together?"Nova dupla":lobby.IsValid()?"Convidar":"Criar sala";
                    if(native.text!=caption)native.text=caption;
                }
            }
            bool visible=!empty && state=="LoadedStats";
            Text label;if(!visible){
                if(captions.TryGetValue(card,out label) && label)label.transform.parent.gameObject.SetActive(false);
                continue;
            }
            label=CardCaption(card);label.transform.parent.gameObject.SetActive(true);
            string value=tag.Length==0?"Vínculo indisponível":PartnerOnCard(tag)+"\n"+(together && tag.StartsWith(pairHere+".",StringComparison.Ordinal)?"Dupla conectada":"Dupla ausente");
            if(label.text!=value)label.text=value;
        }
    }
    static bool SubmitProfile(SaveSlotButton __instance){
        if(!d.duoPage)return true;
        if(d.launch!=null || Time.unscaledTime<d.navigationAfter)return false;
        var state=__instance.saveFileState.ToString();
        if(state=="NotStarted" || state=="OperationInProgress")return false;
        if(state!="Empty" && state!="LoadedStats")return true;
        string tag=d.Binding(__instance.SaveSlotIndex);
        if(state=="Empty" && !Virtual(__instance.SaveSlotIndex)){d.Tell("Use um espaço livre da campanha em dupla.");return false;}
        if(state=="LoadedStats" && tag==""){d.Tell("Este perfil é solo. Escolha um espaço vazio para criar uma campanha.");return false;}
        if(!d.IdentitySafe()){
            if(d.lobby.IsValid()){SteamFriends.ActivateGameOverlayInviteDialog(d.lobby);d.Tell("Convide o parceiro da campanha.");}
            else if(d.room){d.roomType.GetMethod("CreateRoom",F).Invoke(d.room,null);d.Tell("Após criar a sala, selecione o cartão para convidar seu parceiro.");}
            else d.Tell("Aguarde a conexão com a Steam.");
            return false;
        }
        if(tag!="" && !tag.StartsWith(d.Pair()+".",StringComparison.Ordinal)){d.Tell("Este perfil pertence a outra dupla.");return false;}
        d.wantedNew=state=="Empty";d.focusedSlot=__instance.SaveSlotIndex;return true;
    }
}
