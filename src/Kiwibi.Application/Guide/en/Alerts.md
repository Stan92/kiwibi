# Alerts

An **alert rule** tells Kiwibi when to warn you: a board that stops responding, a temperature that's too high, a door that opens… When the rule is triggered, an **alert** opens. You see it on the **Alerts** page, and it goes out by email or as a notification to the people who chose to receive it.

> Only the **super administrator** and **administrators** create and edit rules. A plain user sees the rules and alerts of their places.

## The eight kinds of rules

| What do you want to be told about? | What opens the alert |
|---|---|
| **A reading passes a value** | A reading goes **above** or **below** a threshold, for more than N minutes (10 by default) or **even for a moment**: Kiwibi then also tells you about a spike that is already over. |
| **A reading changes fast** | A reading **rises** or **falls** by a given amount within a given time, from 15 minutes to 24 hours. |
| **Something happens** | The board reports an event: door opened, person detected… |
| **Something lasts too long** | A door stays open, a light stays on… for more than N minutes. |
| **A device has stopped responding** | The board hasn't been heard from for more than N minutes (10 by default). |
| **A device comes back** | The board comes back after being away for more than N minutes (0: every time). A very first connection always notifies. |
| **A battery is running out** | A device's battery will be empty in less than 2, 6 or 24 hours. |
| **No sign** | Nothing moves in a place for several hours: no motion, no door. |

The readings and events offered are the ones your boards announce.

## Creating a rule

1. Open **Alerts** in the menu.
2. In the **Rules** card, choose **Add a rule**. To start from an example ("The freezer is warming up", "Risk of frost"…), choose Find an idea instead.
3. Choose the **watched place** then, under **Which devices?**, **The whole place**, **A room** or **A device**.
4. Tap the kind of rule under **What do you want to be told about?**, then fill in what it asks for: reading, threshold, minutes, event or state. Only what the chosen devices describe or have already sent is offered. A board that hasn't sent anything yet therefore only allows an "offline" or "back online" rule.
5. If the place uses house modes, **Only when the house is set to** limits the rule to some modes.
6. Give the rule a **name**, for example "Damp basement". It's optional: without one, Kiwibi writes it for you.
7. Check **In plain words**, then choose **Add**.

If you have no rules yet, the page offers ready-made examples: one click opens the window already filled in.

### A reading that changes fast

"The freezer warms by 3 °C in an hour" warns you earlier than a threshold, and works without knowing the right temperature.

Choose the reading, **Rises** or **Falls**, **By how much** and **Within how long**. Kiwibi looks back over the last seven days: the largest usual change, and how many times the rule would have alerted. With less than a day of readings, it says it can't tell yet.

The alert ends when the reading is no longer rising (or falling) that fast; that doesn't mean it is back to normal.

### A battery running out

Kiwibi remembers how each device's battery ran down last time, and uses it to tell when it will be empty again. Choose to be notified **2 hours**, **6 hours** or **24 hours before**.

- Kiwibi must have seen this battery run all the way down once, to 5%. Until then, it cannot notify you: keep a **A reading passes a value** rule, battery below 20% for example.
- It is an estimate: it changes with use.
- The alert ends when the battery is recharged.
- A battery-powered sensor takes months to run down: Kiwibi cannot tell when it will run out. For it too, use a threshold.

### "No sign": watching over a loved one

An elderly person lives alone, and usually walks past the detector or opens a door every morning. This rule notifies you if nothing moves for as long as you choose, from 1 to 24 hours. It takes a motion or door sensor in that person's home.

1. In **Find an idea**, choose **Watch over a loved one**: the window opens already filled in.
2. Check **What counts as a sign**: the doors and detectors of the place. A single sign, anywhere, is enough.
3. Choose how long, then the hours to watch, for example from 8:00 AM to 10:00 PM. The count starts again at the beginning of those hours: a quiet night notifies no one.
4. After three days of signs, Kiwibi tells you how many times the rule would have alerted.
5. Turn on **The person living here knows and agrees**. Without it, the rule cannot be saved.

If every detector goes silent, Kiwibi can no longer tell whether someone is moving: it says so in a different message.

When the home is empty, the rule's **⋮** menu offers **Nobody home**: choose the planned return, and watching resumes on its own.

> This is not a medical alert service. An Internet outage, an empty battery or a silenced phone can keep a message from being sent or received.

### An urgent alert

Turn on **Urgent alert** for what can't wait until morning: it notifies even during everyone's quiet hours, except people who turned this off.

> A phone on Do Not Disturb may stay silent, and Kiwibi is not a security alarm.

### A place, a room or a single device

With **The whole place**, the rule covers **every device in the place**, including those added later.

With **A room**, it covers whatever is in that room, including what is moved there later. For a door or a bulb, its own room counts, not its board's. A device taken out of the room is no longer watched by this rule. If the room is deleted, the rule is paused and the place's administrators are notified.

To watch just one, choose **A device**, or create the rule from its page, **Alerts** section: see A device's page. That section also shows the rules of its place and room.

### Pausing, editing, deleting

Tap a rule to edit it. Its **⋮** button also offers **Pause** or **Resume**, and **Move to trash**. Pausing or editing a rule closes its open alerts. A rule moved to the trash can be restored for 30 days (see Trash and history).

## Open alert, ended alert

- A rule opens **only one alert per device** at a time.
- The alert opens once the problem has lasted long enough, and **ends on its own** when it stops: the board comes back, the reading goes back to the right side of the threshold.
- For an event or a return online, the alert stays open for a quarter of an hour: repeats within that quarter hour don't notify you again.
- When a board is offline, its last reading no longer counts. A device that has never connected is not "down".

### An Internet or power outage

If at least three devices in the same place go silent together, you get **a single message**, then a single one when they are back. The list has only one line; **Show the … devices** names them. When they return, Kiwibi says whether it was probably the power or the Internet, if the boards make it possible to tell.

After an outage, a board sends the readings it had kept. Kiwibi goes through them, and a single message tells you what happened in the meantime, with the real times. Automations never react to a late reading.

To see whether other devices go silent too, "stopped responding" is never announced before a little over 3 minutes of silence, except by an urgent rule.

### Finding your alerts

At the top of the page, **Open** shows the open alerts; **All** also shows the ended ones, with their dates. The number of open alerts also appears next to **Alerts** in the menu.

## Who is notified?

A rule notifies **everyone who has access to the place**. Each person chooses, in **My account**, **Notifications** section, whether to receive alerts by email, on their phone, or not at all: see Emails and notifications.

## Quiet hours

Everyone can set their own **quiet hours**, for example from 10:00 PM to 7:00 AM (**My account**, **Notifications** section, **Quiet hours** card). During those hours, emails and notifications wait.

When quiet hours end, if several messages are waiting, you get **a single summary**, by email or as a notification depending on your choices:

- **Still going on**: the alerts that are still open;
- **Ended during your quiet hours**: what sorted itself out, for example an absence and its return on a single line;
- **Messages from Kiwibi**: for example from scenarios and scheduled commands.

**Urgent** rules still notify you: the card lists them. To stop receiving them at night, turn off **Receive urgent alerts during these hours**; this choice is for you only.

A single waiting message goes out as is. Without quiet hours, you're notified at any time. The **None** button removes them.

## Next

- Emails and notifications
- If-then scenarios, to act as well as warn
- Why is my board offline?
