# Wall screens

A wall screen turns a tablet on the wall into a dashboard: the time, the weather, what needs your attention, a place's readings, a chart, a camera's latest photo, and even buttons. The tablet has **its own access**: nothing else in the account can be opened from it.

> The **super administrator** creates screens for the whole account, **administrators** for their places. At most 20 screens per account.

## Creating a screen

1. In the menu, open **Manage** > **Wall screens**, then **Add a wall screen**.
2. Give it a **name**, for example "Hallway" or "Kitchen".
3. Build the screen with widgets (see below). A new screen starts with **Time** and **To check**.
4. Set the **night mode** and the **buttons**, then choose **Create the screen**.

### Widgets

**Add a widget** opens the list:

| Widget | What it shows |
|---|---|
| **Time** | The time and date, in large type. |
| **Weather** | The weather at the first place placed on the map. |
| **To check** | Open alerts and offline devices, or "All is well". |
| **Faulty equipment** | Only failing devices, from one place or all those on the screen: useful to whoever maintains the installation. |
| **Place** | Every device in a place, including those added later. |
| **Device** | A device and its latest readings. |
| **Big value** | A single reading, readable from afar. |
| **Chart** | A reading over the last 24 hours. |
| **Latest photo** | A camera's latest photo. |
| **Button** | A command or a lamp, to tap on the tablet. |
| **House mode** | Home, Away, Night or Vacation, to change on your way past. Anyone in front of the tablet can then see whether the house is empty. |
| **Scene** | A scene to run in one tap, then **Put back as before** for 10 minutes. |

Each widget has a **size**: **Small**, **Wide** or **Full width**. Drag them by their ⠿ handle to move them: the tablet shows them in that order, left to right. The **Landscape** and **Portrait** buttons preview both orientations; in portrait, a wide widget takes the full width. A widget's **…** button adjusts or removes it.

### Buttons

**Button** widgets first need **Allow command buttons**. Only what can be controlled in one gesture, without a warning, is offered: never turning a board off, a drawing, a text or a station list. The tablet only sends each button's exact command.

### The camera, live

The **Latest photo** widget can also show the camera live when the photo is touched. It is off at first, because anyone in front of the tablet will be able to watch, without signing in.

1. First turn on the camera's live view, on its page (see Connect an IP camera).
2. On the screen's page, open the widget's **…** button, then **Adjust**.
3. Turn on **Watch live by touching the photo**, then **Confirm** and **Save**.
4. Confirm with your password. Turning it off doesn't ask for it.

### Night mode

During the night hours you choose (for example from 10:00 PM to 7:00 AM, in the tablet's time), the screen switches to the dark theme and its colors are dimmed.

## Linking a tablet

After **Create the screen**, or with **Link a tablet** in the list, Kiwibi shows:

- a **QR code** to scan with the tablet;
- a **code to type on the tablet**, shaped like "ABCD-EFGH";
- the **link to open on the tablet**, to copy.

This code works only once and lasts 15 minutes. Linking a new tablet cuts off the one that was linked before.

### Installing the screen on the tablet

Installed on the Home Screen, the screen opens full screen, with no bar or button to leave it. The steps are in the window:

**iPad or iPhone (Safari)**

1. Open Safari at your Kiwibi's `/wall` address (for example `https://app.kiwibi.com/wall`).
2. Tap **Share** (the square with an arrow, sometimes behind "⋯"), then **Add to Home Screen** and **Add**.
3. Open the **Wall screen** icon that just appeared.
4. Type the screen's code **in that icon, not in Safari**: a link made in Safari doesn't carry over to the icon.

**Android or other tablet (Chrome, Edge)**

1. Scan the QR code with the camera, or open the `/wall` address and type the code.
2. In the **⋮** menu, choose **Install app** or **Add to Home screen**.
3. Open the **Wall screen** icon: it's already linked.

**To finish**: set the tablet's sleep to "Never". On iPad, **Guided Access** (Settings → Accessibility) keeps the tablet on the wall screen; on Android, **app pinning** (Settings → Security) does the same.

## On the tablet

- The screen updates live.
- **Watch live** opens the camera full screen for 2 minutes. Near the end, **2 more minutes** extends it, up to 10 minutes in a row; with no answer, the usual screen comes back. Nothing is recorded, there is no sound, and the camera's log notes each viewing under the screen's name.
- **Someone passed by** shows for one minute on a camera that has just seen a person. Nothing starts by itself. For a camera that declares this event confidential, first open it in the **Description** tab of its page.
- If the connection drops, it says so ("Disconnected since…") and recovers on its own.
- A tablet that isn't linked yet shows a **Screen code** field and the **Link** button.
- In a browser, the **Full screen** button hides the bars. It disappears once the screen is installed.

## Managing screens

The **Wall screens** list shows each screen's widgets, buttons, night mode and tablet (**Linked**, seen when). **Edit**, **Unlink** (the tablet loses its access right away) and **Delete** are in each row's **⋮** button.

## Next

- Home and favorites
- Integrations
