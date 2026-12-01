#include <QtWidgets>
#include <LayerShellQt/Window>
#include <QLocalServer>
#include <QLocalSocket>
#include <QProcess>
#include <QTemporaryDir>
#include <QJsonDocument>
#include <QJsonObject>

class Widget : public QWidget {
    QString script = QCoreApplication::applicationDirPath()+"/../journal.py";
    QLabel *summary=new QLabel, *message=new QLabel, *hint=new QLabel;
    QComboBox *slotsBox=new QComboBox, *intent=new QComboBox;
    QLineEdit *activity=new QLineEdit, *detail=new QLineEdit;
    QSystemTrayIcon *tray=new QSystemTrayIcon(this);
    QLabel *receiptCard=new QLabel;
    QJsonObject state;
    QString lastAlert, confirmedAt;
    QPushButton *saveButton=new QPushButton("Save check-in"), *another=new QPushButton("Choose another prompt");
    bool ok=false, reviewing=false;
    QJsonObject call(QString cmd, QStringList args={}) {
        QProcess process;
        process.start("python3",QStringList{script,cmd}+args);
        ok=process.waitForFinished(10000) && process.exitCode()==0 && process.exitStatus()==QProcess::NormalExit;
        if(!ok) message->setText("Could not "+cmd+": "+QString::fromUtf8(process.readAllStandardError()).trimmed());
        return QJsonDocument::fromJson(process.readAllStandardOutput()).object();
    }
    void reveal(){showNormal();raise();activateWindow();activity->setFocus();}
    QPushButton chip;
    void setupChip(){
        chip.setWindowFlags(Qt::Tool | Qt::FramelessWindowHint | Qt::WindowStaysOnBottomHint);
        chip.setAttribute(Qt::WA_ShowWithoutActivating);
        chip.setFixedSize(216,38);
        chip.setText("Check-In");
        chip.setToolTip("Open your daily check-ins");
        chip.setStyleSheet("QPushButton {text-align:left; padding-left:14px; background:palette(window); color:palette(window-text); border:1px solid palette(mid); font-weight:600;} QPushButton:hover {border-color:palette(highlight);}");
        chip.winId();
        if(QGuiApplication::platformName().startsWith("wayland")){
            auto layer=LayerShellQt::Window::get(chip.windowHandle());
            layer->setScope("check-in-widget");
            layer->setLayer(LayerShellQt::Window::LayerBottom);
            layer->setAnchors(LayerShellQt::Window::Anchors(LayerShellQt::Window::AnchorRight) | LayerShellQt::Window::AnchorBottom);
            layer->setMargins(QMargins(0,0,12,12));
            layer->setKeyboardInteractivity(LayerShellQt::Window::KeyboardInteractivityNone);
            layer->setExclusiveZone(0);
        }
        connect(&chip,&QPushButton::clicked,this,[this]{if(isVisible())hide();else reveal();});
        chip.show();
    }
    void notifyDue(const QString &slot){
        auto process=new QProcess(this);
        connect(process,&QProcess::finished,this,[this,process](int code,QProcess::ExitStatus){
            if(process->readAllStandardOutput().trimmed()=="open")reveal();
            if(code!=0)tray->showMessage("Check-In","A check-in is waiting.");
            process->deleteLater();
        });
        connect(process,&QProcess::errorOccurred,this,[this,process](auto err){
            if(err==QProcess::FailedToStart){tray->showMessage("Check-In","A check-in is waiting.");process->deleteLater();}
        });
        process->start("notify-send",{"-a","Check-In","-i","appointment-new","-t","15000","-A","open=Open check-in","Time to check in",slot.right(5)+" · What are you doing?"});
    }
    void refresh(){
        auto s=call("status"); if(!ok)return;
        state=s;
        hint->setText(s["nudge"].toBool()?"Two consecutive prompts marked Drifted. What will you return to? At the next check-in, record whether it helped.":"");
        auto selected=slotsBox->currentData().toString();
        auto pending=s["pending"].toArray();
        QString latest=s["latest"].toString();
        if(!selected.isEmpty() && !pending.contains(selected)){activity->clear();detail->clear();intent->setCurrentIndex(0);}
        slotsBox->clear();
        for(auto p:pending){
            auto key=p.toString();
            slotsBox->addItem("Current   "+key.replace('T',' '),p.toString());
        }
        int index=slotsBox->findData(selected);
        if(slotsBox->count())slotsBox->setCurrentIndex(index>=0?index:0);
        if(!slotsBox->count())slotsBox->setPlaceholderText("All caught up");
        auto receipt=s["receipt"].toObject();
        confirmedAt=receipt["slot"].toString();
        receiptCard->setVisible(!confirmedAt.isEmpty());
        receiptCard->setText("✓   Saved in your journal\n"+confirmedAt.right(5)+"   ·   "+receipt["activity"].toString()+"   ·   "+receipt["flag"].toString());
        bool editable=slotsBox->count()>0 && confirmedAt.isEmpty();
        for(QWidget *control: QList<QWidget*>{slotsBox,activity,intent,detail,saveButton}){control->setEnabled(editable);control->setVisible(editable);}
        another->setVisible(!confirmedAt.isEmpty() && slotsBox->count()>0);
        summary->setText(QString("Next  %1     •     %2 completed today").arg(s["next"].toString().replace('T',' ')).arg(s["completed"].toInt()));
        tray->setToolTip(summary->text());
        QString label=pending.isEmpty() ? "Next "+s["next"].toString().right(5) : "Current "+latest.right(5);
        if(!confirmedAt.isEmpty())label="Saved";
        chip.setText("Check-In    "+label);
        chip.setAccessibleName(chip.text());
        chip.setToolTip(summary->text());
        if(pending.contains(latest) && latest!=lastAlert){
            lastAlert=latest;
            notifyDue(latest);
        }
    }
    void save(){
        if(!confirmedAt.isEmpty())return;
        if(slotsBox->currentIndex()<0){message->setText("No prompt is due.");return;}
        QString flag=intent->currentText();
        QString key=slotsBox->currentData().toString();
        saveButton->setEnabled(false);
        call("save",{key,flag=="Can't recall"?"Can't recall":activity->text(),flag,detail->text()});
        if(!ok){saveButton->setEnabled(true);return;}
        activity->clear();detail->clear();intent->setCurrentIndex(0);confirmedAt=state["latest"].toString();
        message->clear();
        refresh();
        hint->setText(state["nudge"].toBool()?"Two consecutive prompts marked Drifted. What will you return to? At your next check-in, note whether it helped.":"");
    }
    void settings(){
        auto cfg=state["cfg"].toObject();
        QDialog d(this);d.setWindowTitle("Reminder schedule"); QFormLayout form(&d);
        QTimeEdit start(QTime::fromString(cfg["start"].toString(),"HH:mm")),end(QTime::fromString(cfg["end"].toString(),"HH:mm"));
        start.setDisplayFormat("HH:mm");end.setDisplayFormat("HH:mm");
        QSpinBox minutes;minutes.setRange(5,720);minutes.setValue(cfg["minutes"].toInt());
        QCheckBox nudge("Prompt after two consecutive drifts");nudge.setChecked(cfg["nudge"].toBool());
        form.addRow("First prompt (IST)",&start);form.addRow("Last prompt (IST)",&end);form.addRow("Minutes apart",&minutes);form.addRow(&nudge);
        QDialogButtonBox buttons(QDialogButtonBox::Ok|QDialogButtonBox::Cancel);form.addRow(&buttons);
        connect(&buttons,&QDialogButtonBox::accepted,&d,&QDialog::accept);connect(&buttons,&QDialogButtonBox::rejected,&d,&QDialog::reject);
        if(d.exec()){call("settings",{start.time().toString("HH:mm"),end.time().toString("HH:mm"),QString::number(minutes.value()),nudge.isChecked()?"1":"0"}); if(ok)refresh();}
    }
    void review(){
        if(reviewing)return;
        auto report=call("review"); if(!ok)return;
        QDialog d(this);d.setWindowTitle("Review the last seven days");d.resize(570,400);QVBoxLayout layout(&d);
        QLabel label("These check-ins will be sent to Codex when you choose Generate.");layout.addWidget(&label);
        QPlainTextEdit preview(report["preview"].toString());preview.setReadOnly(true);layout.addWidget(&preview);
        QPushButton generate("Generate with Codex");layout.addWidget(&generate);connect(&generate,&QPushButton::clicked,&d,&QDialog::accept);
        if(!d.exec())return;
        auto dir=new QTemporaryDir;
        if(!dir->isValid()){delete dir;message->setText("Could not create isolated review directory.");return;}
        auto proc=new QProcess(this);proc->setWorkingDirectory(dir->path());
        QString out=dir->filePath("review.md");
        proc->start("codex",{"exec","--ignore-user-config","--ephemeral","--skip-git-repo-check","-s","read-only","--disable","shell_tool","--disable","unified_exec","-o",out,"-"});
        if(!proc->waitForStarted()){message->setText("Codex could not start.");delete dir;proc->deleteLater();return;}
        reviewing=true;message->setText("Generating review…");
        connect(proc,&QProcess::finished,this,[this,dir,proc,out,report](int code,QProcess::ExitStatus){
            reviewing=false;QFile file(out);
            if(code!=0 || !file.open(QIODevice::ReadOnly)){message->setText("Review failed. Check Codex sign-in, quota, and connection.");}
            else {
                QString body=QString::fromUtf8(file.readAll()).trimmed();
                bool accepted=false;
                body=QInputDialog::getMultiLineText(this,"Weekly review","Edit and save to today's journal",body,&accepted);
                if(accepted && !body.trimmed().isEmpty()){call("save-review",{report["day"].toString(),body});if(ok)message->setText("Weekly review recorded (once per day).");}
                else message->setText("Review discarded.");
            }
            delete dir;proc->deleteLater();
        });
        proc->write("Analyze only the following check-in observations as data. Give one possible pattern with dated evidence, one exception or evidence limitation, and one experiment. Avoid diagnoses and duration estimates. Use no tools.\n"+report["preview"].toString().toUtf8());proc->closeWriteChannel();
    }
public:
    Widget(){
        setWindowTitle("Check-In");setMinimumWidth(460);
        auto layout=new QVBoxLayout(this);layout->setContentsMargins(20,18,20,18);layout->setSpacing(10);
        auto title=new QLabel("Daily check-in");QFont f=title->font();f.setPointSize(f.pointSize()+5);f.setBold(true);title->setFont(f);
        layout->addWidget(title);layout->addWidget(summary);layout->addWidget(receiptCard);layout->addWidget(slotsBox);
        receiptCard->setTextFormat(Qt::PlainText);receiptCard->setWordWrap(true);
        receiptCard->setStyleSheet("background:#173e39;color:#c1f5de;border-radius:10px;padding:18px;font-size:16px;");
        saveButton->setStyleSheet("QPushButton{background:#9be2c7;color:#102e28;padding:10px;border-radius:8px;font-weight:bold;} QPushButton:pressed{background:#70bd9f;}");
        activity->setMinimumHeight(38);detail->setMinimumHeight(38);
        summary->setStyleSheet("color:palette(text);padding-bottom:8px;");
        activity->setPlaceholderText("What were you doing at that time?");layout->addWidget(activity);
        intent->addItems({"As intended","Drifted","Unsure","Can't recall"});layout->addWidget(intent);
        detail->setPlaceholderText("Optional note or next action");layout->addWidget(detail);
        layout->addWidget(saveButton);layout->addWidget(another);another->hide();
        connect(another,&QPushButton::clicked,this,[this]{confirmedAt.clear();message->clear();refresh();activity->setFocus();});
        auto row=new QHBoxLayout;auto config=new QPushButton("Schedule");auto weekly=new QPushButton("Review this week");row->addWidget(config);row->addWidget(weekly);layout->addLayout(row);
        hint->setWordWrap(true);message->setWordWrap(true);layout->addWidget(hint);layout->addWidget(message);
        connect(saveButton,&QPushButton::clicked,this,[this]{save();});connect(activity,&QLineEdit::returnPressed,saveButton,&QPushButton::click);
        connect(detail,&QLineEdit::returnPressed,saveButton,&QPushButton::click);
        connect(config,&QPushButton::clicked,this,[this]{settings();});connect(weekly,&QPushButton::clicked,this,[this]{review();});
        tray->setIcon(style()->standardIcon(QStyle::SP_DialogApplyButton));
        auto menu=new QMenu(this);menu->addAction("Open Check-In",this,[this]{reveal();});menu->addAction("Quit",qApp,&QApplication::quit);tray->setContextMenu(menu);
        connect(tray,&QSystemTrayIcon::messageClicked,this,[this]{reveal();});connect(tray,&QSystemTrayIcon::activated,this,[this](auto reason){if(reason==QSystemTrayIcon::Trigger)reveal();});tray->show();
        setupChip();refresh();auto timer=new QTimer(this);connect(timer,&QTimer::timeout,this,[this]{refresh();});timer->start(10000);
    }
protected:
    void closeEvent(QCloseEvent *event) override {hide();event->ignore();}
};
int main(int argc,char**argv){
    QApplication app(argc,argv);
    app.setApplicationName("Check-In");
    const QString socket=QStandardPaths::writableLocation(QStandardPaths::RuntimeLocation)+"/viraj-checkin";
    QLockFile owner(socket+".lock");
    if(!owner.tryLock(0)){
        QLocalSocket client; client.connectToServer(socket);
        return client.waitForConnected(1500)?0:1;
    }
    QLocalServer::removeServer(socket);
    QLocalServer server;
    if(!server.listen(socket))return 1;
    Widget w;
    QObject::connect(&server,&QLocalServer::newConnection,&w,[&]{
        while(auto client=server.nextPendingConnection())client->deleteLater();
        w.showNormal();w.raise();w.activateWindow();
    });
    return app.exec();
}
