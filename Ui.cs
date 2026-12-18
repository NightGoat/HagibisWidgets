using System;
using System.Collections.Generic;
using System.Globalization;

sealed class Ui {
    static readonly Ui English=new Ui("en","en-US",0);
    static readonly Ui Russian=new Ui("ru","ru-RU",1);
    static readonly Ui Swedish=new Ui("sv","sv-SE",2);

    readonly int column;
    public string Code {get;}
    public CultureInfo Culture {get;}

    Ui(string code,string culture,int column){
        Code=code;
        Culture=CultureInfo.GetCultureInfo(culture);
        this.column=column;
    }
    static Ui Find(string code){
        switch(code){
            case "en": return English;
            case "ru": return Russian;
            case "sv": return Swedish;
            default: return null;
        }
    }
    public static Ui Resolve(string preference,CultureInfo systemCulture=null){
        return Find(preference) ?? Find((systemCulture??CultureInfo.CurrentUICulture).TwoLetterISOLanguageName) ?? English;
    }
    public string this[string key] {get{return Strings[key][column];}}
    public string Format(string key,params object[] values){
        return String.Format(Culture,this[key],values);
    }

    static readonly Dictionary<string,string[]> Strings=new Dictionary<string,string[]>{
        {"Settings",new[]{"Settings","Настройки","Inställningar"}},
        {"Sensors",new[]{"Sensors","Датчики","Sensorer"}},
        {"SensorLimit",new[]{"Alert at","Порог тревоги","Varna vid"}},
        {"HeatHelp",new[]{"Alert after 10 seconds at or above the threshold. Clears when the temperature falls more than 5 °C below it.","Если температура держится на пороге или выше 10 секунд, появится предупреждение. Оно исчезнет при снижении более чем на 5 °C от порога.","Varning efter 10 sekunder vid eller över gränsen. Försvinner när temperaturen är mer än 5 °C under gränsen."}},
        {"SensorWidgetOff",new[]{"Enable CPU and RAM on the Display tab.","Включи «CPU и RAM» на вкладке «Экран».","Aktivera CPU och RAM under Skärm."}},
        {"SensorIdle",new[]{"Checking sensors…","Проверяем датчики…","Kontrollerar sensorer…"}},
        {"SensorAvailable",new[]{"Temperature readings available","Показания температуры доступны","Temperaturvärden tillgängliga"}},
        {"SensorUnavailable",new[]{"No temperature readings available","Показания температуры недоступны","Inga temperaturvärden tillgängliga"}},
        {"SensorHelp",new[]{"A dash means no reading is available for that device.","Прочерк означает, что для устройства нет показаний.","Ett streck betyder att enheten saknar mätvärde."}},
        {"SensorPending",new[]{"Save to apply changes.","Изменения вступят в силу после сохранения.","Spara för att använda ändringarna."}},
        {"Screen",new[]{"Display","Экран","Skärm"}},
        {"SelectDisplay",new[]{"Show widgets on this display","Показывать виджеты на экране","Visa widgetar på den här skärmen"}},
        {"AutomaticDisplay",new[]{"Automatic  ·  Hagibis 960 × 640","Автоматически  ·  Hagibis 960 × 640","Automatiskt  ·  Hagibis 960 × 640"}},
        {"PrimaryDisplay",new[]{"primary","основной","primär"}},
        {"DisconnectedDisplay",new[]{"disconnected","отключён","frånkopplad"}},
        {"StartWithWindows",new[]{"Start when I sign in to Windows","Запускать при входе в Windows","Starta när jag loggar in i Windows"}},
        {"Widgets",new[]{"Widgets","Виджеты","Widgetar"}},
        {"Clock",new[]{"Clock","Часы","Klocka"}},
        {"DateCalendar",new[]{"Date and calendar","Дата и календарь","Datum och kalender"}},
        {"Weather",new[]{"Weather","Погода","Väder"}},
        {"SystemMeters",new[]{"CPU and RAM","CPU и RAM","CPU och RAM"}},
        {"PhotoFrame",new[]{"Photo frame and cat","Фоторамка и котик","Fotoram och katt"}},
        {"SpotifyInstead",new[]{"Show Spotify instead of CPU and RAM during playback","Spotify вместо CPU и RAM при воспроизведении","Visa Spotify i stället för CPU och RAM vid uppspelning"}},
        {"Photos",new[]{"Photos","Фото","Foton"}},
        {"PhotoFolder",new[]{"Photo folder","Папка с фотографиями","Fotomapp"}},
        {"Browse",new[]{"Browse…","Выбрать…","Bläddra…"}},
        {"PhotoInterval",new[]{"Change photo every","Смена снимка каждые","Byt foto var"}},
        {"Seconds",new[]{"sec.","сек.","sek."}},
        {"PhotoHelp",new[]{"JPG, PNG, BMP and GIF files from the selected folder.\r\nPhotos are cropped to fit the frame. The cat appears when there are no photos.","JPG, PNG, BMP и GIF из выбранной папки.\r\nСнимки обрезаются по центру. Когда фотографий нет, в рамке появляется котик.","JPG-, PNG-, BMP- och GIF-filer från den valda mappen.\r\nFotona beskärs för att passa ramen. Katten visas när det saknas foton."}},
        {"EnterCity",new[]{"Enter a city and click Search","Введите город и нажмите «Найти»","Ange en stad och klicka på Sök"}},
        {"Search",new[]{"Search","Найти","Sök"}},
        {"SelectedCity",new[]{"Selected city","Выбранный город","Vald stad"}},
        {"WeatherHelp",new[]{"City search and weather by Open-Meteo. Weather updates every 10 minutes.","Поиск и погода от Open-Meteo. Данные обновляются каждые 10 минут.","Stadssökning och väder från Open-Meteo. Vädret uppdateras var tionde minut."}},
        {"Appearance",new[]{"Appearance","Оформление","Utseende"}},
        {"Theme",new[]{"Theme","Тема","Tema"}},
        {"Classic",new[]{"Classic","Классическая","Klassiskt"}},
        {"Sunset",new[]{"Sunset","Закат","Solnedgång"}},
        {"Aurora",new[]{"Northern lights","Северное сияние","Norrsken"}},
        {"Monochrome",new[]{"Monochrome","Монохромная","Monokromt"}},
        {"CustomColors",new[]{"Custom colors","Свои цвета","Egna färger"}},
        {"ClockDigits",new[]{"Clock digits","Цифры часов","Klockans siffror"}},
        {"Date",new[]{"Date","Дата","Datum"}},
        {"CatBackground",new[]{"Cat background","Фон котика","Kattens bakgrund"}},
        {"ColorHelp",new[]{"Click a swatch to change its color.","Нажмите на образец, чтобы изменить цвет.","Klicka på ett färgprov för att byta färg."}},
        {"Night",new[]{"Night mode","Ночь","Nattläge"}},
        {"DimSchedule",new[]{"Dim widgets on a schedule","Затемнять виджеты по расписанию","Dämpa widgetarnas ljusstyrka enligt schema"}},
        {"StartTime",new[]{"Start","Начало","Start"}},
        {"EndTime",new[]{"End","Конец","Slut"}},
        {"NightBrightness",new[]{"Night brightness, %","Яркость ночью, %","Ljusstyrka på natten, %"}},
        {"NightHelp",new[]{"Uses the Windows local time. Dimming applies to widgets, including photos.","По местному времени Windows. Затемнение действует только внутри приложения, включая фотографии.","Windows lokala tid används. Dämpningen gäller widgetarna, inklusive fotona."}},
        {"Calendar",new[]{"Calendar","Календарь","Kalender"}},
        {"ShowEvents",new[]{"Show events below the date","Показывать события под датой","Visa händelser under datumet"}},
        {"IcalAddress",new[]{"iCal address (when the Google tab is unused)","Адрес iCal (если не используется вкладка Google)","iCal-adress (om Google-fliken inte används)"}},
        {"TestCalendar",new[]{"Test","Проверить","Testa"}},
        {"CalendarTomorrow",new[]{"Shows tomorrow's events when today has none.","Если сегодня нет событий, показываем завтрашние.","Visar morgondagens händelser om dagens kalender är tom."}},
        {"TestCalendarHint",new[]{"Click Test to check the link.","Нажмите «Проверить» для проверки ссылки.","Klicka på Testa för att kontrollera länken."}},
        {"InvalidIcal",new[]{"Enter an iCal link in the form https://calendar.google.com/calendar/ical/….ics","Нужна ссылка https://calendar.google.com/calendar/ical/… .ics","Ange en iCal-länk i formatet https://calendar.google.com/calendar/ical/….ics"}},
        {"CheckingCalendar",new[]{"Checking calendar…","Проверяю календарь…","Kontrollerar kalendern…"}},
        {"CalendarAvailable",new[]{"Calendar is available. Events today: {0}.","Календарь доступен. Событий на сегодня — {0}.","Kalendern är tillgänglig. Antal händelser i dag: {0}."}},
        {"CalendarLoadError",new[]{"Couldn't load the calendar. Check the link and your connection.","Не удалось загрузить календарь. Проверьте ссылку и сеть.","Det gick inte att läsa in kalendern. Kontrollera länken och anslutningen."}},
        {"CalendarHelp",new[]{"Updates every 5 minutes. If today has no events, tomorrow's schedule appears. Click the calendar to see the next three events.\r\n\r\nTo remove the iCal link, clear the field and save.","Обновление каждые 5 минут. Если сегодня нет событий, увидите расписание на завтра. Нажмите на календарь для просмотра следующих трёх событий.\r\n\r\nЧтобы удалить ссылку iCal, очистите поле и сохраните.","Uppdateras var femte minut. Om dagens kalender är tom visas morgondagens schema. Klicka på kalendern för att se de nästa tre händelserna.\r\n\r\nRensa fältet och spara för att ta bort iCal-länken."}},
        {"Save",new[]{"Save","Сохранить","Spara"}},
        {"Cancel",new[]{"Cancel","Отмена","Avbryt"}},
        {"CityQueryShort",new[]{"Enter at least two letters","Введите хотя бы две буквы","Ange minst två bokstäver"}},
        {"Searching",new[]{"Searching…","Идёт поиск…","Söker…"}},
        {"CityNotFound",new[]{"City not found. Try another name.","Город не найден. Попробуйте другое название.","Staden hittades inte. Prova ett annat namn."}},
        {"ChooseCity",new[]{"Choose a city from the list","Выберите город из списка","Välj en stad i listan"}},
        {"CitySearchFailed",new[]{"Couldn't reach Open-Meteo. Try again.","Нет связи с Open-Meteo. Попробуйте ещё раз.","Det gick inte att nå Open-Meteo. Försök igen."}},
        {"SelectWidget",new[]{"Select at least one widget.","Выберите хотя бы один виджет.","Välj minst en widget."}},
        {"SearchBeforeSaving",new[]{"Click Search and choose a city before saving.","Нажмите «Найти» и выберите город перед сохранением.","Klicka på Sök och välj en stad innan du sparar."}},
        {"DifferentTimes",new[]{"Choose different start and end times.","Укажите разное время начала и окончания.","Ange olika start- och sluttider."}},
        {"SignInAndSelect",new[]{"Sign in and select at least one calendar.","Войдите и выберите хотя бы один календарь.","Logga in och välj minst en kalender."}},
        {"PrivateIcal",new[]{"Paste the secret iCal address from Google Calendar.","Вставьте закрытый адрес iCal из Google Календаря.","Klistra in den hemliga iCal-adressen från Google Kalender."}},
        {"EnableCalendarWidget",new[]{"Turn on the Date and calendar widget to show events.","Для календаря включите виджет «Дата и календарь».","Aktivera widgeten Datum och kalender för att visa händelser."}},
        {"SaveFailed",new[]{"Couldn't save settings","Не удалось сохранить настройки","Det gick inte att spara inställningarna"}},
        {"StartupShortcutOccupied",new[]{"Another application already uses the startup shortcut.","Ярлык автозагрузки занят другой программой.","Ett annat program använder redan genvägen för autostart."}},
        {"Language",new[]{"Interface language","Язык интерфейса","Gränssnittsspråk"}},
        {"WindowsLanguage",new[]{"Match Windows","Как в Windows","Samma som Windows"}},
        {"Stockholm",new[]{"Stockholm","Стокгольм","Stockholm"}},
        {"UseGoogle",new[]{"Use Google instead of an iCal link","Использовать Google вместо ссылки iCal","Använd Google i stället för en iCal-länk"}},
        {"RefreshCalendars",new[]{"Refresh list","Обновить список","Uppdatera listan"}},
        {"SignOut",new[]{"Sign out","Выйти","Logga ut"}},
        {"RevokePrompt",new[]{"Sign out of Google and revoke access?\r\n\r\nGoogle will revoke all permissions for this account in the Google Cloud project, including access for other apps in the same project. Sign-in data on this PC will be removed immediately. Canceling settings will not restore access.","Выйти из Google и отозвать доступ?\r\n\r\nGoogle отключит все разрешения этого аккаунта для проекта Google Cloud, включая другие приложения того же проекта. Данные входа на этом ПК будут удалены сразу. Кнопка «Отмена» не восстановит доступ.","Logga ut från Google och återkalla åtkomsten?\r\n\r\nGoogle återkallar alla behörigheter för kontot i Google Cloud-projektet, även för andra appar i samma projekt. Inloggningsuppgifterna på den här datorn tas bort direkt. Åtkomsten återställs inte om du avbryter inställningarna."}},
        {"RevokeTitle",new[]{"Revoke Google access","Отозвать доступ Google","Återkalla Google-åtkomst"}},
        {"Revoking",new[]{"Revoking access through Google…","Отзываю доступ через Google…","Återkallar åtkomst via Google…"}},
        {"RevokeRetry",new[]{"Google didn't confirm revocation. Sign-in data was kept. Try signing out again later.","Google не подтвердил отзыв. Данные сохранены. Повторите выход позже.","Google bekräftade inte återkallelsen. Inloggningsuppgifterna sparades. Försök logga ut igen senare."}},
        {"InvalidTokenPrompt",new[]{"Google says the token is already invalid. Full revocation is unconfirmed. Check access at myaccount.google.com/connections.\r\n\r\nRemove local sign-in data?","Google сообщил, что токен уже недействителен. Полный отзыв не подтверждён. Проверьте доступ на myaccount.google.com/connections.\r\n\r\nУдалить локальные данные входа?","Google säger att token redan är ogiltig. En fullständig återkallelse har inte bekräftats. Kontrollera åtkomsten på myaccount.google.com/connections.\r\n\r\nTa bort lokala inloggningsuppgifter?"}},
        {"InvalidToken",new[]{"Invalid token","Токен недействителен","Ogiltig token"}},
        {"RevocationUnconfirmed",new[]{"Revocation is unconfirmed. Check your Google Account connections.","Отзыв не подтверждён. Проверьте подключения в аккаунте Google.","Återkallelsen har inte bekräftats. Kontrollera anslutningarna i ditt Google-konto."}},
        {"RevokeNetworkError",new[]{"Google hasn't confirmed revocation. Check your connection and try signing out again.","Нет подтверждения от Google. Проверьте сеть и повторите выход.","Google har inte bekräftat återkallelsen. Kontrollera anslutningen och försök logga ut igen."}},
        {"Revoked",new[]{"Google confirmed revocation. Sign-in data was removed.","Google подтвердил отзыв доступа. Данные входа удалены.","Google bekräftade återkallelsen. Inloggningsuppgifterna togs bort."}},
        {"LocalSignInRemoved",new[]{"Sign-in data was removed from this PC. Check access in your Google Account.","Данные удалены с ПК. Проверьте доступ в аккаунте Google.","Inloggningsuppgifterna togs bort från datorn. Kontrollera åtkomsten i ditt Google-konto."}},
        {"UpdateSettingsFailed",new[]{"Couldn't update the settings file. Try saving again.","Не удалось обновить настройки на диске. Повторите сохранение.","Det gick inte att uppdatera inställningsfilen. Försök spara igen."}},
        {"SignInDataStillSaved",new[]{"Sign-in data is still on disk. Free up space or check access to the settings file, then click Save.","Данные входа остались на диске. Освободите место или проверьте доступ к файлу настроек и нажмите «Сохранить».","Inloggningsuppgifterna finns kvar på disken. Frigör utrymme eller kontrollera åtkomsten till inställningsfilen. Klicka sedan på Spara."}},
        {"SaveError",new[]{"Save error","Ошибка сохранения","Fel vid sparning"}},
        {"GoogleEventSource",new[]{"Events come from Google calendars.","Источник событий — календари Google.","Händelser hämtas från Google Kalender."}},
        {"BrowserError",new[]{"Couldn't open the browser.","Не удалось открыть браузер.","Det gick inte att öppna webbläsaren."}},
        {"SignInGoogle",new[]{"Sign in with Google…","Войти через Google…","Logga in med Google…"}},
        {"SignInAgain",new[]{"Sign in again…","Войти заново…","Logga in igen…"}},
        {"OAuthFileHelp",new[]{"For first-time sign-in, choose an OAuth client JSON file. Here's how to get it from Google Cloud:","Для первого входа выберите JSON-файл клиента OAuth. Как получить его в Google Cloud:","Välj en JSON-fil för en OAuth-klient första gången du loggar in. Så hämtar du den från Google Cloud:"}},
        {"OAuthStepApi",new[]{"1. Select a project and enable the Google Calendar API","1. Выберите проект и включите Google Calendar API","1. Välj ett projekt och aktivera Google Calendar API"}},
        {"OAuthStepPlatform",new[]{"2. Set up Google Auth Platform (External)","2. Настройте Google Auth Platform (External)","2. Konfigurera Google Auth Platform (External)"}},
        {"OAuthStepAudience",new[]{"3. In Audience, add your address under Test users","3. В Audience добавьте свой адрес в Test users","3. Lägg till din adress under Test users på sidan Audience"}},
        {"OAuthStepClient",new[]{"4. Create a Desktop app client and download the JSON","4. Создайте клиент Desktop app и скачайте JSON","4. Skapa en Desktop app-klient och ladda ned JSON-filen"}},
        {"OAuthSignInHelp",new[]{"Then click “Sign in with Google…”. Access is read-only. The file stays on your computer.","Затем нажмите «Войти через Google…». Доступ только для чтения. Файл остаётся на вашем компьютере.","Klicka sedan på ”Logga in med Google…”. Åtkomsten gäller bara läsning. Filen stannar på din dator."}},
        {"NoReadableCalendars",new[]{"No calendars with permission to read events.","Нет доступных календарей с правом чтения событий.","Det finns inga kalendrar där du har läsbehörighet för händelser."}},
        {"SelectCalendarColors",new[]{"Select calendars. Click a swatch to change its color.","Отметьте календари. Нажмите на цвет для его изменения.","Markera kalendrar. Klicka på ett färgprov för att byta färg."}},
        {"CalendarColor",new[]{"Color for {0}","Цвет {0}","Färg för {0}"}},
        {"ReuseOAuthPrompt",new[]{"Use the saved OAuth client? Click No to choose a new JSON file.","Использовать сохранённый OAuth-клиент? Нажмите «Нет», чтобы выбрать новый JSON.","Använd den sparade OAuth-klienten? Klicka på Nej för att välja en ny JSON-fil."}},
        {"GoogleSignIn",new[]{"Google sign-in","Вход в Google","Google-inloggning"}},
        {"ChooseOAuthFile",new[]{"Select a Google OAuth client JSON file for a desktop app","Выберите JSON клиента Google для настольного приложения","Välj en JSON-fil för en Google OAuth-klient för datorappar"}},
        {"InvalidOAuthFile",new[]{"Choose a Desktop app client JSON file from Google Cloud.","Нужен JSON клиента типа Desktop app из Google Cloud.","Välj en JSON-fil för en Desktop app-klient från Google Cloud."}},
        {"FinishBrowserSignIn",new[]{"Finish signing in in your browser…","Завершите вход в браузере…","Slutför inloggningen i webbläsaren…"}},
        {"LoadingCalendars",new[]{"Loading calendars…","Получаю список календарей…","Hämtar kalendrar…"}},
        {"SignInTimeout",new[]{"Sign-in timed out. Try again.","Время ожидания истекло. Повторите вход.","Inloggningen tog för lång tid. Försök igen."}},
        {"GoogleApiError",new[]{"Check that the Calendar API is enabled and both permissions are granted.","Проверьте, включён ли Calendar API и выданы ли оба разрешения.","Kontrollera att Calendar API är aktiverat och att båda behörigheterna har beviljats."}},
        {"GoogleTokenError",new[]{"Google rejected the request. Check Test users and sign in again.","Google отклонил запрос. Проверьте Test users и войдите заново.","Google avvisade begäran. Kontrollera Test users och logga in igen."}},
        {"SignInFailed",new[]{"Sign-in did not finish. Check your connection and Google Cloud OAuth settings.","Вход не завершён. Проверьте сеть и настройки OAuth в Google Cloud.","Inloggningen slutfördes inte. Kontrollera anslutningen och OAuth-inställningarna i Google Cloud."}},
        {"OpenPhotoFolder",new[]{"Open photo folder","Открыть папку с фото","Öppna fotomappen"}},
        {"RefreshWeather",new[]{"Refresh weather","Обновить погоду","Uppdatera vädret"}},
        {"Exit",new[]{"Exit","Выход","Avsluta"}},
        {"Offline",new[]{"Offline","Нет связи","Ingen anslutning"}},
        {"NoInternet",new[]{"No internet","Нет интернета","Inget internet"}},
        {"Restored",new[]{"Back online","Связь восстановлена","Ansluten igen"}},
        {"Overheat",new[]{"OVERHEATING","ПЕРЕГРЕВ","ÖVERHETTNING"}},
        {"Loading",new[]{"Loading…","Загрузка…","Laddar…"}},
        {"Clear",new[]{"Clear","Ясно","Klart"}},
        {"Cloudy",new[]{"Cloudy","Облачно","Molnigt"}},
        {"Overcast",new[]{"Overcast","Пасмурно","Mulet"}},
        {"Fog",new[]{"Fog","Туман","Dimma"}},
        {"Drizzle",new[]{"Drizzle","Морось","Duggregn"}},
        {"Snow",new[]{"Snow","Снег","Snö"}},
        {"Thunder",new[]{"Thunderstorm","Гроза","Åska"}},
        {"Storm",new[]{"Storm","Гроза","Åska"}},
        {"WetStart",new[]{"in {0} min","через {0} мин","om {0} min"}},
        {"WetEnd",new[]{"{0} min left","ещё {0} мин","{0} min kvar"}},
        {"WetNow",new[]{"Now","Сейчас","Nu"}},
        {"Rain",new[]{"Rain","Дождь","Regn"}},
        {"GoogleCalendar",new[]{"Google Calendar","Google Календарь","Google Kalender"}},
        {"GoogleReconnect",new[]{"Open Settings → Google and sign in again.","Откройте настройки → Google и войдите повторно.","Öppna Inställningar → Google och logga in igen."}},
        {"Tomorrow",new[]{"Tomorrow","Завтра","I morgon"}},
        {"Ended",new[]{"Ended","Завершено","Avslutat"}},
        {"Today",new[]{"Today","Сегодня","I dag"}},
        {"Now",new[]{"Now","Сейчас","Pågår"}},
        {"InMinutes",new[]{"In {0} min","Через {0} мин","Om {0} min"}},
        {"InHours",new[]{"In {0} h","Через {0} ч","Om {0} tim"}},
        {"InHoursMinutes",new[]{"In {0} h {1} min","Через {0} ч {1} мин","Om {0} tim {1} min"}},
        {"AllDay",new[]{"All day","Весь день","Hela dagen"}},
        {"NoEvents",new[]{"No events","Нет событий","Inga händelser"}},
        {"SinceYesterday",new[]{"Since yesterday","Со вчера","Sedan i går"}},
        {"Untitled",new[]{"Untitled","Без названия","Namnlös"}},
        {"Busy",new[]{"Busy","Занято","Upptagen"}},
        {"OpenSettings",new[]{"Settings…","Настройки…","Inställningar…"}},
    };
}

