package tech.virajs.checkin;

import android.Manifest;
import android.app.Activity;
import android.content.*;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.util.*;

public class Home extends Activity {
    TextView status,help;
    EditText activity,note;
    Spinner slots,intent;
    Button save,another,folder;
    TextView receipt;
    LinearLayout form;
    Store store;
    String notice="";
    ArrayList<String> choices=new ArrayList<>();
    boolean busy;
    @Override public void onCreate(Bundle state){
        super.onCreate(state);store=new Store(this);
        ScrollView scroll=new ScrollView(this);LinearLayout page=new LinearLayout(this);
        page.setBackgroundColor(0xff142225);
        page.setOrientation(LinearLayout.VERTICAL);scroll.addView(page);setContentView(scroll);
        int pad=(int)(20*getResources().getDisplayMetrics().density);
        page.setPadding(pad,pad,pad,pad);
        page.setOnApplyWindowInsetsListener((v,in)->{page.setPadding(pad,pad+in.getSystemWindowInsetTop(),pad,pad+in.getSystemWindowInsetBottom());return in;});
        TextView title=new TextView(this);title.setText("Check-In");title.setTextSize(30);page.addView(title);
        status=new TextView(this);status.setTextSize(19);page.addView(status);
        receipt=new TextView(this);receipt.setTextSize(18);receipt.setPadding(pad,pad,pad,pad);receipt.setBackgroundColor(0xff204a40);receipt.setTextColor(0xffccffea);receipt.setVisibility(View.GONE);page.addView(receipt);
        another=button(page,"Choose another prompt",v->{store.prefs.edit().remove("receipt").apply();refresh();});
        another.setVisibility(View.GONE);
        form=new LinearLayout(this);form.setPadding(pad,pad,pad,pad);form.setBackgroundColor(0xff203034);form.setVisibility(View.GONE);form.setOrientation(LinearLayout.VERTICAL);page.addView(form);
        slots=new Spinner(this);slots.setContentDescription("Scheduled prompt");form.addView(slots);
        activity=new EditText(this);activity.setSingleLine();activity.setHint("What were you doing?");form.addView(activity);
        intent=new Spinner(this);intent.setContentDescription("Intention");intent.setAdapter(adapter(Arrays.asList(Store.FLAGS)));form.addView(intent);
        note=new EditText(this);note.setHint("Optional note or next action");form.addView(note);
        save=button(form,"Save check-in",v->answer());save.setEnabled(false);save.setBackgroundTintList(android.content.res.ColorStateList.valueOf(0xff9be2c7));save.setTextColor(0xff102e28);
        for(EditText input:new EditText[]{activity,note}){
            input.setSingleLine(true);input.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_DONE);
            input.setOnEditorActionListener((v,id,event)->{if(id==android.view.inputmethod.EditorInfo.IME_ACTION_DONE){answer();return true;}return false;});
        }
        button(page,"Refresh from Syncthing",v->refresh());
        folder=button(page,"Select synced folder",v->{Intent pick=new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
            pick.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION|Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
            startActivityForResult(pick,1);});
        if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)
            button(page,"Enable reminders",v->requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},2));
        help=new TextView(this);page.addView(help);
    }
    ArrayAdapter<String> adapter(List<String> list){ArrayAdapter<String> a=new ArrayAdapter<>(this,android.R.layout.simple_spinner_item,list);a.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);return a;}
    Button button(LinearLayout p,String label,View.OnClickListener cb){Button b=new Button(this);b.setAllCaps(false);b.setText(label);b.setOnClickListener(cb);p.addView(b);return b;}
    final Handler timer=new Handler(Looper.getMainLooper());
    final Runnable tick=new Runnable(){public void run(){refresh();timer.postDelayed(this,30000);}};
    @Override protected void onResume(){super.onResume();tick.run();}
    @Override protected void onPause(){timer.removeCallbacks(tick);super.onPause();}
    @Override protected void onActivityResult(int req,int result,Intent data){
        super.onActivityResult(req,result,data);
        if(req!=1 || result!=RESULT_OK || data==null || data.getData()==null)return;
        Uri uri=data.getData();busy=true;
        Store.worker.execute(()->{try{
            getContentResolver().takePersistableUriPermission(uri,data.getFlags()&(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION));
            new Store(this).connect(uri);notice="Folder connected.";
        }catch(Exception e){notice=e.getMessage();}
        runOnUiThread(()->{busy=false;refresh();});});
    }
    void answer(){
        if(busy || form.getVisibility()!=View.VISIBLE || slots.getSelectedItemPosition()<0)return;
        String key=choices.get(slots.getSelectedItemPosition()),flag=intent.getSelectedItem().toString();
        String text=flag.equals("Can't recall")?flag:activity.getText().toString().trim();
        if(text.isEmpty()){activity.setError("Enter an activity");return;}
        String extra=note.getText().toString().trim();
        busy=true;((android.view.inputmethod.InputMethodManager)getSystemService(INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(activity.getWindowToken(),0);form.setVisibility(View.GONE);receipt.setVisibility(View.VISIBLE);
        receipt.setText("Saving "+key.substring(11)+"…");another.setVisibility(View.GONE);
        Store.worker.execute(()->{
            try{
                Store live=new Store(this);live.refresh(false);live.save(key,text,flag,extra);
                live.refresh(false);Tile.display(this,live);
                runOnUiThread(()->{if(isDestroyed())return;activity.setText("");note.setText("");intent.setSelection(0);
                    receipt.setText("✓ Saved on this phone · "+key.substring(11)+"\n"+text+" · "+flag);
                    status.setText(live.summary());notice="";busy=false;refresh();});
            }catch(Exception e){runOnUiThread(()->{notice=e.getMessage();busy=false;refresh();});}
        });
    }
    void showResult(Store s){
        String id=s.prefs.getString("receipt","");
        String data=s.prefs.getString(id,"");
        boolean confirmed=false;
        if(!data.isEmpty())try{
            org.json.JSONObject event=new org.json.JSONObject(data);
            confirmed=s.latest.compareTo(event.getString("answered"))<=0;
            if(confirmed){
                String sync=s.prefs.getBoolean("sent/"+id,false)?"Ready for Syncthing":"Waiting to export";
                receipt.setText("✓ Saved on this phone · "+event.getString("slot").replace('T',' ')+"\n"+
                    event.getString("activity")+" · "+event.getString("flag")+"\n"+sync);
            }
        }catch(org.json.JSONException ignored){}
        receipt.setVisibility(confirmed?View.VISIBLE:View.GONE);
        another.setVisibility(confirmed && !choices.isEmpty()?View.VISIBLE:View.GONE);
        form.setVisibility(!confirmed && !choices.isEmpty()?View.VISIBLE:View.GONE);
    }
    void refresh(){
        if(busy)return;busy=true;save.setEnabled(false);
        String selected=slots.getSelectedItemPosition()>=0?choices.get(slots.getSelectedItemPosition()):"";
        Store.worker.execute(()->{
            Store s=new Store(this);
            try{s.refresh();Tile.display(this,s);}catch(Exception e){s.warning=e.getMessage();}
            runOnUiThread(()->{if(isDestroyed())return;busy=false;store=s;
                if(!selected.isEmpty() && !s.pending.contains(selected)){activity.setText("");note.setText("");intent.setSelection(0);}
                choices=new ArrayList<>(s.pending);slots.setAdapter(adapter(choices));
                if(choices.contains(selected))slots.setSelection(choices.indexOf(selected));
                status.setText(s.summary());save.setEnabled(!choices.isEmpty());showResult(s);
                folder.setText(s.tree==null?"Select synced folder":"Change synced folder");
                help.setText((notice.isEmpty()?"":notice+"\n")+(s.warning==null?"":s.warning)+"\n"+
                    (s.tree==null?"Select Myself → Viraj → Check-In Sync after Syncthing has copied it.":"Schedule set on Linux · India time"));
            });
        });
    }
}
