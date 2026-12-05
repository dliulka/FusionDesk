using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FusionDesk
{
    /// <summary>
    /// The language of the island, the menu of FusionDesk, the search and the start messages: "ru" or "en". The setting
    /// ui.language is "auto" (the default: the language of Windows, Russian or English), "ru" or "en". The Russian text is
    /// the key. Gfx draws every text through T, so a label is translated where it is drawn; a text without an entry stays
    /// Russian.
    /// </summary>
    static class Loc
    {
        /// <summary>The language in use now: "ru" or "en".</summary>
        public static string Lang = "ru";

        [DllImport("kernel32.dll")]
        static extern ushort GetUserDefaultUILanguage();

        /// <summary>The primary language of Russian: the low 10 bits of its language id (0x0419 is ru-RU).</summary>
        const int RussianPrimary = 0x19;

        /// <summary>True when the display language of Windows is Russian.</summary>
        public static bool WindowsIsRussian()
        {
            try { return (GetUserDefaultUILanguage() & 0x3FF) == RussianPrimary; }
            catch (Exception) { return true; }
        }

        /// <summary>The language for a setting value: "ru" and "en" as they are, anything else ("auto") follows Windows.</summary>
        public static string Resolve(string preference)
        {
            if (preference == "ru" || preference == "en") return preference;
            return WindowsIsRussian() ? "ru" : "en";
        }

        /// <summary>Takes the language of the setting; true when the language in use changed.</summary>
        public static bool Refresh(string preference)
        {
            string lang = Resolve(preference);
            if (lang == Lang) return false;
            Lang = lang;
            return true;
        }

        static readonly CultureInfo ruCulture = new CultureInfo("ru-RU"), enCulture = new CultureInfo("en-US");

        /// <summary>The culture for dates and day names.</summary>
        public static CultureInfo Culture { get { return Lang == "en" ? enCulture : ruCulture; } }

        static readonly Dictionary<string, string> en = new Dictionary<string, string>
        {
            // the island
            { "Ничего не играет", "Nothing is playing" },
            { "Непрочитано", "Unread" },
            { "Секундомер", "Stopwatch" },
            { "Таймер", "Timer" },
            { "Пуск", "Start" },
            { "Пауза", "Pause" },
            { "Круг", "Lap" },
            { "Сброс", "Reset" },
            { "Время вышло", "Time is up" },
            { "мин", "min" },
            { "Открыть в программе", "Open in program" },
            { "Открываю", "Opening" },
            { "Программы перетаскиванием не запускаются", "Programs are not started by a drop" },
            { "Нет программы для этого файла", "No program for this file" },
            { "Не открылся", "Could not open" },
            { "Включите музыку или видео", "Play some music or a video" },
            { "Показывать нагрузку", "Show system load" },
            { "Прозрачность", "Transparency" },
            { "Яркость", "Brightness" },
            { "Прозрачность в игре", "Transparency in game" },
            { "В играх", "In games" },
            { "Всегда", "Always" },
            { "Время", "Time" },
            { "ЦП", "CPU" },
            { "ОЗУ", "RAM" },
            { "Сеть", "Network" },
            { "Батарея", "Battery" },
            { "БАТ", "BAT" },
            { "Б/с", "B/s" },
            { "КБ/с", "KB/s" },
            { "МБ/с", "MB/s" },

            // the start menu: search, quick switches, pins, running programs
            { "Поиск: приложения, параметры, файлы", "Search: apps, settings, files" },
            { "Громкость", "Volume" },
            { "нет адаптера", "no adapter" },
            { "недоступен", "unavailable" },
            { "Вкл", "On" },
            { "Выкл", "Off" },
            { "ЗАКРЕПЛЕНО", "PINNED" },
            { "Все приложения ›", "All apps ›" },
            { "Откройте «Все приложения» и щёлкните правой кнопкой по нужному: он закрепится здесь", "Open “All apps” and right-click the one you want: it will be pinned here" },
            { "ВСЕ ПРИЛОЖЕНИЯ", "ALL APPS" },
            { "правый клик — закрепить или открепить", "right click — pin or unpin" },
            { "‹ Закреплённые", "‹ Pinned" },
            { "в меню «Пуск» нет ярлыков", "there are no shortcuts in the Start menu" },
            { "ЗАПУЩЕНО", "RUNNING" },
            { "Ищем файлы…", "Searching files…" },
            { "Приложение", "App" },
            { "Параметры Windows", "Windows Settings" },
            { "Откроется в браузере", "Opens in the browser" },
            { "Искать в интернете: ", "Search the web: " },
            { "Сон", "Sleep" },
            { "Блокировка", "Lock" },
            { "Выйти", "Sign out" },
            { "Перезагрузка", "Restart" },
            { "Выключение", "Shut down" },
            { "Подтвердить", "Confirm" },
            { "Проводник", "File Explorer" },
            { "Документы", "Documents" },
            { "Загрузки", "Downloads" },
            { "Параметры", "Settings" },

            // the chevron's flyout
            { "Сейчас нет запущенных программ", "No programs are running" },
            { "Ищем значки…", "Looking for icons…" },
            { "ЗАПУЩЕННЫЕ ПРОГРАММЫ", "RUNNING PROGRAMS" },
            { "У программы нет окна: открыть её отсюда нельзя", "This program has no window, so it can't be opened from here" },
            { "Щелчок — открыть окно · правый клик — действия", "Click — open the window · right click — actions" },
            { "Колесо мыши — прокрутка, всего ", "Scroll with the mouse wheel, total " },
            { "‹ Назад", "‹ Back" },
            { "Открыть окно", "Open window" },
            { "Закрыть окно", "Close window" },
            { "Открепить от островка", "Unpin from the island" },
            { "Закрепить на островке", "Pin to the island" },
            { "Открыть папку программы", "Open program folder" },

            // the appearance page
            { "ОФОРМЛЕНИЕ", "APPEARANCE" },
            { "Обычно", "Normal" },
            { "Цвет", "Colour" },
            { "Стиль", "Style" },
            { "Стекло", "Glass" },
            { "Матовое", "Matte" },
            { "Капелька", "Droplet" },
            { "Плоское", "Flat" },
            { "Неон", "Neon" },
            { "Фото фона", "Background photo" },
            { "Выбрать фото…", "Choose photo…" },
            { "Убрать фото", "Remove photo" },
            { "Фото для фона островка", "Photo for the island background" },
            { "Картинки", "Pictures" },
            { "Все файлы", "All files" },

            // Windows settings pages, as the search lists them
            { "Звук", "Sound" },
            { "Экран", "Display" },
            { "Питание и спящий режим", "Power & sleep" },
            { "Сеть и интернет", "Network & internet" },
            { "Режим полёта", "Airplane mode" },
            { "Точка доступа", "Mobile hotspot" },
            { "Уведомления", "Notifications" },
            { "Фокусировка", "Focus" },
            { "Ночной свет", "Night light" },
            { "Обновление Windows", "Windows Update" },
            { "Приложения и возможности", "Apps & features" },
            { "Автозагрузка", "Startup apps" },
            { "Учётные записи", "Accounts" },
            { "Дата и время", "Date & time" },
            { "Язык и регион", "Language & region" },
            { "Мышь", "Mouse" },
            { "Персонализация", "Personalisation" },
            { "Конфиденциальность", "Privacy" },
            { "Хранилище", "Storage" },
            { "О системе", "About" },
            { "Диспетчер задач", "Task Manager" },
            { "Панель управления", "Control Panel" },

            // the menu of FusionDesk (the gear and the tray)
            { "Скрыть нижнюю панель Windows (вместо неё островок)", "Hide the Windows bottom bar (the island replaces it)" },
            { "Панель задач", "Taskbar" },
            { "Включить стилизацию", "Turn on styling" },
            { "Обычная (Windows)", "Normal (Windows)" },
            { "Прозрачная", "Transparent" },
            { "Цветная", "Coloured" },
            { "Размытие", "Blur" },
            { "Акрил", "Acrylic" },
            { "Когда окно развёрнуто", "When a window is maximised" },
            { "Как обычно", "As usual" },
            { "Цвет оттенка…", "Tint colour…" },
            { "Непрозрачность оттенка", "Tint opacity" },
            { "Виджеты", "Widgets" },
            { "Диски", "Disks" },
            { "Заблокировать позиции", "Lock positions" },
            { "Сбросить расположение", "Reset layout" },
            { "Нагрузка в островке", "System load in the island" },
            { "Клавиша Win открывает меню островка", "The Win key opens the island's menu" },
            { "Положение и высота островка", "Island position and height" },
            { "Высота", "Height" },
            { "Отступ сверху", "Top margin" },
            { "Сдвиг по горизонтали", "Horizontal shift" },
            { "34 px (как было)", "34 px (as before)" },
            { "0 px (у края)", "0 px (at the edge)" },
            { "6 px (как было)", "6 px (as before)" },
            { "Левее", "Left" },
            { "По центру (как было)", "Centred (as before)" },
            { "Правее", "Right" },
            { "Цвет акцента…", "Accent colour…" },
            { "Язык", "Language" },
            { "Как в Windows", "As in Windows" },
            { "Русский", "Russian" },
            { "Запускать вместе с Windows", "Start with Windows" },
            { "Папка настроек", "Settings folder" },
            { "Выход", "Exit" },

            // the messages at start
            { "FusionDesk: настройки по умолчанию", "FusionDesk: default settings" },
            { "Настройки не найдены", "Settings not found" },
            { "Файла настроек нет, и резервной копии тоже. Программа запущена с настройками по умолчанию.", "There is no settings file and no backup. The program has started with the default settings." },
            { "FusionDesk запущен", "FusionDesk is running" },
            { "Панель задач, виджеты и Dynamic Island. Настройки — правый клик по значку.", "Taskbar, widgets and Dynamic Island. Settings: right-click the icon." },
        };

        /// <summary>The text in the current language: the English entry in en mode, else the text itself.</summary>
        public static string T(string ru)
        {
            if (Lang != "en" || string.IsNullOrEmpty(ru)) return ru;
            string v;
            return en.TryGetValue(ru, out v) ? v : ru;
        }
    }
}
