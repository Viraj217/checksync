package tech.virajs.checkin;

import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import org.json.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.time.*;
import java.time.temporal.ChronoUnit;
import java.util.*;
import java.util.concurrent.*;

final class Store {
    static final ExecutorService worker=Executors.newSingleThreadExecutor();
    static final ZoneId IST=ZoneId.of("Asia/Kolkata");
    static final String[] FLAGS={"As intended","Drifted","Unsure","Can't recall"};
    static String stamp(LocalDateTime time){return time.truncatedTo(ChronoUnit.MINUTES).toString();}
    static LocalDateTime now(){return LocalDateTime.now(IST);}
    final SharedPreferences prefs;
    final ContentResolver resolver;
    Uri tree;
    String warning="";
    String next="", latest="";
    final ArrayList<String> pending=new ArrayList<>();
    int missed;
    Store(Context c){prefs=c.getSharedPreferences("checkin",0);resolver=c.getContentResolver();
        String uri=prefs.getString("tree","");if(!uri.isEmpty())tree=Uri.parse(uri);}
    Uri doc(String id){return DocumentsContract.buildDocumentUriUsingTree(tree,id);}
    String root(){return DocumentsContract.getTreeDocumentId(tree);}
    Map<String,Uri> files() throws IOException {
        Map<String,Uri> names=new HashMap<>();
        Uri children=DocumentsContract.buildChildDocumentsUriUsingTree(tree,root());
        try(Cursor cursor=resolver.query(children,new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME,DocumentsContract.Document.COLUMN_DOCUMENT_ID},null,null,null)){
            if(cursor==null)throw new IOException("Folder unavailable");
            while(cursor.moveToNext())names.put(cursor.getString(0),doc(cursor.getString(1)));
        }
        return names;
    }
    String read(Uri uri)throws IOException{
        try(InputStream input=resolver.openInputStream(uri);ByteArrayOutputStream out=new ByteArrayOutputStream()){
            if(input==null)throw new IOException("File unavailable");
            byte[] buffer=new byte[8192];int size;
            while((size=input.read(buffer))!=-1)out.write(buffer,0,size);
            return out.toString("UTF-8");
        }
    }
    String loadState(Map<String,Uri> names)throws Exception{
        Uri state=names.get("state.json");
        if(state==null)throw new IOException("Select Check-In Sync after Syncthing has received state.json.");
        String raw=read(state);JSONObject object=new JSONObject(raw);
        if(object.getInt("version")!=1 || object.getJSONArray("schedule").length()==0)throw new IOException("Unsupported schedule");
        object.getJSONArray("completed");
        return raw;
    }
    void connect(Uri uri)throws Exception{
        tree=uri;String raw=loadState(files());
        if(!prefs.edit().putString("tree",uri.toString()).putString("state",raw).commit())throw new IOException("Cannot save folder selection");
    }
    void save(String slot,String activity,String flag,String note)throws Exception{
        if(!pending.contains(slot))throw new IOException("Already answered or no longer due");
        JSONObject event=new JSONObject().put("slot",slot).put("activity",activity).put("flag",flag)
            .put("note",note).put("answered",stamp(now()));
        String key="answer-"+UUID.randomUUID()+".json";
        if(!prefs.edit().putString(key,event.toString()).putString("receipt",key).commit())throw new IOException("Unable to store this answer");
    }
    void refresh()throws Exception{refresh(true);}
    void refresh(boolean exchange)throws Exception{
        pending.clear();warning="";next="";latest="";missed=0;
        String raw=prefs.getString("state","");
        Map<String,Uri> names=null;
        if(exchange && tree!=null)try{names=files();raw=loadState(names);prefs.edit().putString("state",raw).apply();}
        catch(Exception e){warning=e.getMessage();names=null;}
        if(raw.isEmpty())return;
        JSONObject state=new JSONObject(raw);Set<String> done=new HashSet<>();
        JSONArray completed=state.getJSONArray("completed");
        for(int i=0;i<completed.length();i++)done.add(completed.getString(i));
        for(Map.Entry<String,?> pair:prefs.getAll().entrySet()){
            String key=pair.getKey();if(!key.startsWith("answer-"))continue;
            String data=(String)pair.getValue();String slot=new JSONObject(data).getString("slot");
            done.add(slot);
            if(names==null || prefs.getBoolean("sent/"+key,false))continue;
            try{
                Uri file=names.get(key);
                if(file==null)file=DocumentsContract.createDocument(resolver,doc(root()),"application/json",key);
                if(file==null)throw new IOException("Cannot create sync file");
                try(OutputStream out=resolver.openOutputStream(file,"wt")){
                    if(out==null)throw new IOException("Cannot write sync file");
                    out.write(data.getBytes(StandardCharsets.UTF_8));
                }
                prefs.edit().putBoolean("sent/"+key,true).commit();
            }catch(Exception e){warning="Saved on phone; retrying sync: "+e.getMessage();}
        }
        LocalDateTime t=now();
        JSONArray history=state.getJSONArray("schedule");
        for(int i=0;i<history.length();i++){
            JSONObject c=history.getJSONObject(i);LocalDateTime from=LocalDateTime.parse(c.getString("since"));
            LocalDateTime until=i+1<history.length()?LocalDateTime.parse(history.getJSONObject(i+1).getString("since")):t.plusDays(2);
            int mins=c.getInt("minutes");if(mins<5)throw new IOException("Invalid schedule");
            for(LocalDate day=from.toLocalDate();!day.isAfter(until.toLocalDate()) && !day.isAfter(t.toLocalDate().plusDays(2));day=day.plusDays(1)){
                LocalDateTime end=day.atTime(LocalTime.parse(c.getString("end")));
                for(LocalDateTime s=day.atTime(LocalTime.parse(c.getString("start")));!s.isAfter(end);s=s.plusMinutes(mins)){
                    if(s.isBefore(from)||!s.isBefore(until))continue;
                    String key=stamp(s);
                    if(s.isAfter(t)){if(next.isEmpty())next=key;continue;}
                    latest=key;pending.clear();if(t.isBefore(s.plusMinutes(mins)) && !done.contains(key))pending.add(key);
                }
            }
        }
        Collections.reverse(pending);

    }
    String summary(){
        if(next.isEmpty())return "Connect synced folder";
        try{
            String raw=prefs.getString(prefs.getString("receipt",""),"");
            if(!raw.isEmpty()){
                JSONObject event=new JSONObject(raw);
                if(latest.compareTo(event.getString("answered"))<=0)
                    return "✓ Saved "+event.getString("slot").substring(11)+(missed>0?" · "+missed+" missed":" · Next "+next.substring(11));
            }
        }catch(JSONException ignored){}
        if(pending.isEmpty())return "Next "+next.substring(11);
        return "Current "+latest.substring(11);
    }
}
