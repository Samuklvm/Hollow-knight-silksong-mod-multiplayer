using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

// The four physical cards are views. Only their campaign indexes change.
// Original campaigns from 1.2 keep their original indexes.
public sealed partial class Dupla {
    const int FirstDuoSlot=10001, Capacity=32;
    static bool Virtual(int index){return TestIndex(index) || index>=FirstDuoSlot && index<FirstDuoSlot+Capacity+4;}
    static string archiveRoot;
    static readonly object archiveLock=new object();
    readonly List<int> catalogue=new List<int>();
    int page;
    GameObject pager;
    Text pageText;
    Button prevPage,nextPage;
    float navigationAfter;
    int PageCount {get{return (catalogue.Count+3)/4;}}
    static string FileFor(int index){if(TestIndex(index))return Path.Combine(archiveRoot,"TesteLocal","teste-"+(index-TestStart+1)+".dat");return Path.Combine(archiveRoot,"campanha-"+(index-FirstDuoSlot+1)+".dat");}
    void InstallArchive(Harmony h){
        archiveRoot=Path.Combine(Application.persistentDataPath,"XvX-Duplas","Campanhas");
        h.Patch(AccessTools.Method(typeof(Platform),"IsSaveSlotIndexValid"),null,new HarmonyMethod(typeof(Dupla),"ValidArchive"));
        Hook(h,typeof(SaveSlotButton),"get_SaveSlotIndex",null,"CardIndex");
        Hook(h,typeof(DesktopPlatform),"IsSaveSlotInUse","ArchiveExists",null);
        Hook(h,typeof(DesktopPlatform),"ReadSaveSlot","ArchiveRead",null);
        Hook(h,typeof(DesktopPlatform),"WriteSaveSlot","ArchiveWrite",null);
        Hook(h,typeof(DesktopPlatform),"ClearSaveSlot","ArchiveDelete",null);
    }
    static void ValidArchive(int __0,ref bool __result){if(Virtual(__0))__result=true;}
    static void CardIndex(ref int __result){
        if(!d.duoPage || __result<1 || __result>4)return;
        int position=d.page*4+__result-1;
        if(position<d.catalogue.Count)__result=d.catalogue[position];
    }
    static bool ArchiveExists(int __0,Action<bool> __1){
        if(!Virtual(__0))return true;
        bool exists=File.Exists(FileFor(__0));CoreLoop.InvokeNext(delegate{if(__1!=null)__1(exists);});return false;
    }
    static bool ArchiveRead(int __0,Action<byte[]> __1){
        if(!Virtual(__0))return true;
        byte[] data=null;try{lock(archiveLock){var path=FileFor(__0);if(File.Exists(path))data=File.ReadAllBytes(path);}}
        catch(IOException e){UnityEngine.Debug.LogException(e);}catch(UnauthorizedAccessException e){UnityEngine.Debug.LogException(e);}
        CoreLoop.InvokeNext(delegate{if(__1!=null)__1(data);});return false;
    }
    static bool ArchiveWrite(int __0,byte[] __1,Action<bool> __2){
        if(!Virtual(__0))return true;
        bool ok=false;
        try{lock(archiveLock){
            if(__1==null || __1.Length==0)throw new InvalidDataException("Dados de campanha vazios.");
            string file=FileFor(__0);Directory.CreateDirectory(Path.GetDirectoryName(file));string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    stream.Write(__1,0,__1.Length);stream.Flush(true);}
                if(File.Exists(file))File.Replace(tmp,file,file+".bak");else File.Move(tmp,file);
                ok=true;
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }}catch(IOException e){UnityEngine.Debug.LogException(e);}catch(UnauthorizedAccessException e){UnityEngine.Debug.LogException(e);}
        CoreLoop.InvokeNext(delegate{if(__2!=null)__2(ok);});return false;
    }
    static bool ArchiveDelete(int __0,Action<bool> __1){
        if(!Virtual(__0))return true;
        bool ok=false;try{lock(archiveLock){var file=FileFor(__0);File.Delete(file+".bak");File.Delete(file);ok=true;}}
        catch(IOException e){UnityEngine.Debug.LogException(e);}catch(UnauthorizedAccessException e){UnityEngine.Debug.LogException(e);}
        CoreLoop.InvokeNext(delegate{if(__1!=null)__1(ok);});return false;
    }
    void PrepareCatalogue(){
        catalogue.Clear();page=0;
        // Keep legacy slots in their original files. Fill gaps on that page only
        // with private archive IDs, so a solo file can never become a duo card.
        if(Enumerable.Range(1,4).Any(i=>Binding(i)!="" || File.Exists(FileFor(FirstDuoSlot+Capacity+i-1)) || Binding(FirstDuoSlot+Capacity+i-1)!="")){
            for(int i=1;i<=4;i++)catalogue.Add(Binding(i)!=""?i:FirstDuoSlot+Capacity+i-1);
        }
        for(int i=0;i<Capacity;i++)catalogue.Add(FirstDuoSlot+i);
    }
    void RetireLegacySlot(int index){
        if(!duoPage || index<1 || index>4)return;
        int position=catalogue.IndexOf(index);
        if(position>=0)catalogue[position]=FirstDuoSlot+Capacity+index-1;
    }
    SaveSlotButton[] Cards(){var ui=UIManager.instance;return ui && ui.saveProfileScreen?ui.saveProfileScreen.GetComponentsInChildren<SaveSlotButton>(true):new SaveSlotButton[0];}
    void LoadCards(bool redraw){
        foreach(var card in Cards()){
            card.ClearCache();
            if(redraw){
                // The visible selector needs ResetButton's animated Prepare branch.
                // With doAnimate=false it clears every visual and only preloads.
                card.ResetButton(GameManager.instance,true,true);
            }else{
                card.ForcePreloadSave(GameManager.instance);
            }
        }
    }
    void ChangePage(int step){
        if(!duoPage || active || launch!=null || Time.unscaledTime<navigationAfter)return;
        var cards=Cards();
        if(cards.Length==0 || cards.Any(c=>c.saveFileState.ToString()=="NotStarted" || c.saveFileState.ToString()=="OperationInProgress" || c.clearSavePrompt && c.clearSavePrompt.gameObject.activeInHierarchy && c.clearSavePrompt.alpha>.1f))return;
        int dest=Mathf.Clamp(page+step,0,PageCount-1);if(dest==page)return;
        page=dest;navigationAfter=Time.unscaledTime+.5f;focusedSlot=-1;
        foreach(var value in captions.Values)if(value)value.transform.parent.gameObject.SetActive(false);
        LoadCards(true);UpdatePager();
    }
    Text PagerLabel(Transform parent,string value,float left,float right){
        var o=new GameObject(value,typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));
        var r=(RectTransform)o.transform;r.SetParent(parent,false);r.anchorMin=new Vector2(left,0);r.anchorMax=new Vector2(right,1);
        r.offsetMin=r.offsetMax=Vector2.zero;var t=o.GetComponent<Text>();t.font=modelText.font;t.material=modelText.material;t.fontStyle=modelText.fontStyle;
        t.resizeTextForBestFit=true;t.resizeTextMinSize=10;t.resizeTextMaxSize=23;t.fontSize=23;t.alignment=TextAnchor.MiddleCenter;t.text=value;return t;
    }
    Button PageAction(Transform p,string title,float a,float b,int dir){
        var t=PagerLabel(p,title,a,b);var button=t.gameObject.AddComponent<Button>();button.targetGraphic=t;
        var color=button.colors;color.highlightedColor=new Color(.95f,.85f,.69f);color.disabledColor=new Color(.4f,.4f,.44f);button.colors=color;
        button.onClick.AddListener(delegate{ChangePage(dir);});return button;
    }
    void ShowPager(UIManager ui){
        if(!pager){
            pager=new GameObject("Páginas da dupla",typeof(RectTransform));var r=(RectTransform)pager.transform;
            r.SetParent(ui.saveProfileScreen.transform,false);r.anchorMin=new Vector2(.30f,.122f);r.anchorMax=new Vector2(.70f,.163f);r.offsetMin=r.offsetMax=Vector2.zero;
            prevPage=PageAction(r,"Anterior",0,.32f,-1);pageText=PagerLabel(r,"Página",.32f,.68f);pageText.raycastTarget=false;
            nextPage=PageAction(r,"Próxima",.68f,1,1);UpdatePager();
        }else UpdatePager();
    }
    void UpdatePager(){if(!pager)return;prevPage.GetComponent<Text>().text=L("Anterior");nextPage.GetComponent<Text>().text=L("Próxima");pageText.text=L("Página")+" "+(page+1)+" / "+PageCount;prevPage.interactable=page>0;nextPage.interactable=page+1<PageCount;}
}
