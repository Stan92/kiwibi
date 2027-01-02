# The device page

Every device has its own page: open it from the **Devices** list, the Home page, the map or the search. Everything is there, organized in tabs: no need to scroll to control the device.

## The header

The header stays visible whatever the tab:

- the **status** (online or offline) and when the device was last seen;
- its **room**, if it has one, and its **place**: tap it to see where it is on a small map;
- its **latest readings**, three at most;
- the **Automate** and **⋮** (more actions) buttons.

The board's model, identifier, program version and SDK version are at the very bottom of the page, under **Technical details**.

**Edit**, in the **⋮** menu, changes the name, the place, the category, the location and the **Available to the assistant** box (see Kiwa).

**Automate** suggests the alerts and automations possible with this device (see Creating an automation). It is reserved for administrators and the super administrator.

### More actions

The **⋮** menu gathers the rare actions. It is reserved for administrators and the super administrator, except **View on the map**, offered to everyone when the device or its place has a location.

- **Restart** and **Turn off the device**: only if the board says it can, and grayed out while it is offline. Once turned off, the board cannot be turned back on from here: you have to unplug it and plug it back in.
- **Change the key**: creates a new key. The old one stops working at once; the board only reconnects after receiving the new one.
- **Unlink the board**: your password is asked again. The board can no longer connect, but the device and its history stay. To link one again, choose **Link a board**.
- **Move to trash**: the device disappears and its board is cut off. It can come back from the trash, with its readings, events and photos.

### Why offline?

When the device is not online, a **Why offline?** box shows under the header: the most likely cause, and what to do, in order. Details are in Why is my board offline?.

### Camera monitoring

On a camera's page, a box says whether it is watching right now, until when, and why. **Adjust** chooses when it is paused: see Pausing a camera.

## The tabs

A tab only appears if it has something to show: no **Photos** tab for a thermometer, for example. The open tab is kept in the page address (`?tab=measures`…), so you can bookmark it or share it with another member.

### Commands

One card per function ("Heating", "Light", "Radio"…), with its settings and buttons. They come from what the board can do: nothing is written in advance in Kiwibi.

- A setting is sent as soon as you change it. A thin animated bar runs along the top of the card until the device answers, then a short message says whether it is done.
- While offline, commands are grayed out: the device could not receive anything.
- A setting's **⋮** button offers, depending on the setting, **For a while…**, **Schedule…** and **Add to favorites** (it then also shows on your Home page).
- A simple user sees the values but cannot change them.
- On a phone, each function folds up; its state can be read without opening it.

#### For a limited time

In a setting's **⋮** menu, **For a while…** applies it for a chosen time, then Kiwibi restores the previous value. Handy for "turn on the lamp for an hour" or "water for a quarter of an hour".

1. Open the setting's **⋮** menu, then **For a while…**.

2. Choose the value and the duration (**For**: from 5 minutes to 8 hours, or **Other duration**, up to 24 hours).
3. Choose **Send**.

While the time runs, a line says until when, with **Stop now** (the previous value comes back at once) and **Extend** (15 minutes, 30 minutes, 1 hour or 2 hours more).

> Kiwibi does not restore the old value if someone changed the setting in the meantime. If the device is offline when it is time to go back, Kiwibi retries for 10 minutes, then notifies you.

This option only exists for settings whose current value the board reports: without it, Kiwibi would not know what to restore.

### Automations

Everything Kiwibi does by itself with this device. The number next to the tab's name says how many there are.

- **Upcoming**: the next three times, with a link to this device's calendar.
- **Scheduled commands**: what is sent at a set time. See Scheduled commands.
- **Scenarios**: all those this device takes part in, whether it triggers them, holds them back ("Only if") or is controlled by them. See If-then scenarios. **New scenario** opens one with this device already chosen.

When its place is paused, a banner says so, and **Upcoming** is hidden.

### Readings

The device's readings, with their chart.

1. Pick the quantity (temperature, humidity…) among the tiles.
2. Pick the period: **1 hour**, **24 hours**, **7 days** or **30 days**.

The gray band behind temperature or humidity shows what is **usual** in your home at that time of day. It appears after two weeks of readings, on charts of up to 7 days.

For a **battery** that is running down, Kiwibi tells how long until it is empty, based on the same device's last full discharge. The forecast is dotted on the chart, and **Notify me before** prepares the alert rule. Until it has seen a full discharge, down to 5%, it says so.

Below the chart, a sentence says whether **readings are missing**. Periods without readings are striped: touch them to see when, and why if Kiwibi knows. **View** opens **Readings kept**: how many readings, what is missing, and the device's rhythm, over 24 hours, 7 days or 30 days. A new device must first send about twenty readings: before that, Kiwibi doesn't know its rhythm and says nothing.

A **very short spike** is not lost: for each minute, Kiwibi keeps the lowest and the highest value.

**Export** prepares a file to download.

1. Check the readings, and add other devices if needed: ten at most in one file.
2. Pick the period: **7 days**, **Last month** or **Two dates**, up to one year.
3. Choose the file: **Excel**, **PDF report**, **CSV** for other software, or **JSON** for a program.
4. For Excel, CSV and JSON, pick **All readings** or **One row per hour** (the average, the lowest and the highest).
5. Tap **Download**.

The **PDF report** is made to be read or printed. The first page gives the key points: the time spent within limits, the days to look at, what is missing. Each measurement then has its own page, with its charts and the list of its excursions. The limits are the thresholds of your alerts; without an alert on a threshold, the report only shows the readings. It holds forty measurements at most, and says so if it leaves some out. The super administrator can put their own logo on it. This report shows the readings received: it is not a certificate.

The Excel file has two sheets: **Readings**, and **What's missing**, with the times of each gap. Beyond one million rows, Kiwibi makes a CSV, because Excel couldn't open it all. You can also ask Kiwa for the Excel file, except for confidential readings.

**Show values** shows the same figures as a table. The chart updates by itself.

Below the readings, **Status** sums up the board's health when it reports it: disconnections, time online, Wi-Fi signal, last start.

### Photos

For a camera: the photos received, newest first. Tap a photo to open it full size.

- **Select** lets you delete several; **Delete all** erases them all. This is final in Kiwibi; the board keeps its own.
- On a **person detected** photo, the **It is not a person** button reports that the camera's AI got it wrong. **It is a person** takes that back. These opinions are included in the export of your data, to measure the camera's mistakes.

Photos are deleted automatically after a delay set by whoever hosts Kiwibi.

### Log

What happened to the device, in four tabs:

- **Events**: door opened, motion, going online or offline, command finished…
- **Faults**: when it wasn't working, why and for how long. It is the fault log, limited to this device.
- **Sent commands**: each command, who sent it, its result and its date. A command for a while reads "For 1 h"; going back reads "End of duration".
- **Settings** (administrators and super administrator): what was changed on the device in Kiwibi, by whom (a person, the assistant, Kiwibi support…) and when. See also the settings history.

**Events**, **Faults** and **Sent commands** can be filtered by type and by **Period**. **Show all** removes the filters.

### Alerts

The alert rules watching the device: its own and those covering its whole place. **Add a rule** creates one. See Alerts.

### Description

This tab is reserved for administrators and the super administrator. It only exists for a board that describes its own readings, events and commands.

**Descriptions**: for each reading, event or command, the sentence written by the author of the board's program ("Board text"). You can write your own instead: it replaces the board's everywhere in Kiwibi. **Use the board's text** goes back to the original. If the board changes its text after you, the label **The board changed its text** says so.

The Kiwa assistant reads your texts without further approval. The board's texts, only if you tick **Give the board's texts to the assistant**: read them first, as one of them could hold an instruction aimed at the AI. If the board changes one, your approval is asked again.

**Confidential data**: tick **Keep “…” to myself** so that a piece of data is read neither by the assistant nor by the email bulletin. You still see it in Kiwibi. Some boards tick some by default (a camera's person detection, for example).

Choose **Save** to keep your changes.

## On a phone

The page keeps the same tabs. Each function in the **Commands** tab folds up with its arrow; its state stays readable next to the title.

## Next

- A gateway's bulbs
- Alerts
- Scheduled commands
- Why is my board offline?
