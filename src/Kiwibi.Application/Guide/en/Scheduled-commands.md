# Scheduled commands

A scheduled command goes out on its own: turn the watering on every day at 7:00 AM, lower the heating in the evening, switch a lamp off in an hour… It doesn't need an AI key.

> The **super administrator** and **administrators** schedule, edit and pause. Every member sees the schedules of their places.

## Scheduling a command

A command is scheduled from its device's page, as shown here, or from **Automations**, **Scheduled commands** tab: **Schedule a command**.

1. Open the device, **Automations** tab.
2. In the **Scheduled commands** card, choose **Schedule** (or, in the **Commands** tab, a setting's **⋮** menu, **Schedule…**).
3. Choose the **command** and its value (for example "On or off", state "Turn on").
   For a bulb gateway, first choose the **device**: one bulb, **All the lights**, or the gateway itself.
4. Under **When?**, choose **At a set time**, **At sunrise** or **At sunset**.
5. Choose the **repeat**: **Once**, on a given day; or **Every week**, on the days you want.
6. Give the **time** or, with the sun, the **offset**: at that very moment, or up to two hours before or after.
7. Choose **Schedule**.

The time is kept with your browser's time zone when you schedule it: "10:00 PM" stays 10:00 PM in summer and winter.

### The lights in a room

"Turn off the living room at 11:00 PM": in **Automations**, **Scheduled commands** tab, choose **Schedule a command**, then **A room** under **What?**. Tap the room or **The whole home**, and choose **Turn on** or **Turn off**.

At the set time, Kiwibi checks which lights are in the room: a lamp added to it later will follow too. Plugs and heating are left alone. This schedule is edited in **Automations**, **Scheduled commands** tab. If the room is deleted, it is paused and its author is notified.

### A scene

The same window offers **A scene** when you have one: movie night at 9:00 PM. It runs as it is at that time. If it is deleted, the schedule stops and its author is notified.

### With the sun

The time changes every day: Kiwibi works it out from the position of the device's place. Without a position on the map, sunrise and sunset can't be chosen. The window shows the next times. If the place's position changes, the next times are worked out again; if it loses its position, the schedule is paused.

If the device is offline at the set time, Kiwibi keeps trying for 10 minutes, then gives up and lets you know (**Automations** category, see Emails and notifications). A missed run is never replayed later, and a command never goes out twice.

With **All the lights**, every bulb the gateway reports at the set time gets the command. If one doesn't answer, the others still obey, and the message names it.

Never scheduled: turning a board off, a drawing, a station list, renaming or removing a bulb. An account has at most 50 schedules. A "once" schedule is deleted 30 days after it ran.

### For a while

Some settings also offer **For a while…**, in their **⋮** menu: the value changes right away, then Kiwibi puts back the previous one after the chosen time, unless the setting was changed in the meantime. Meanwhile, the page offers **Stop now** and **Extend**.

### The list

In the device's **Automations** tab, the **Scheduled commands** card shows, for each schedule, its **next time**, its **last time** and its result, with **Edit**, **Pause** / **Resume** and **Move to trash** in its **⋮** button. Above it, **Upcoming** gives the next three times, and **See in the calendar** opens the calendar for that device only.

All the account's schedules are also gathered in **Automations**, **Scheduled commands** tab. Tap one to open its device.

> A schedule runs in its author's name, with their rights at that moment. If they lose access to the place, it's paused and the place's administrators are notified. Whoever edits or resumes a schedule becomes its author.

### Pausing

**Pause everything**, at the top right of the **Automations** page (**Pause** on a phone), stops the schedules and scenarios of one place, or of all of them, for a while (see Pause everything). Runs planned during the pause are not sent and not caught up. The end of a "for a while" command still goes out.

## The calendar

**Automations**, **Calendar** tab, shows what is going to run and how past runs went.

- **Day**, **Week**, **Month** change the view; the arrows and **Today** move around; tap the date shown to jump to a given day.
- **Filter** opens the filters: **Place** and **Device** narrow the list; **Only mine** keeps only your schedules; **Include timed endings** adds the returns of "for a while" commands. **Clear all** removes them all.
- The **week** is arranged by time of day: night, morning, afternoon, evening. The **day** is a timeline, with the current time and, if the place's position is known, sunrise and sunset.
- The color and icon are the device's. Past runs fade: a check mark when done, a triangle when something needs a look. A run struck through will not go out, or did not.
- Each run shows its state: **Planned**, **Will be skipped**, **Done**, **Failed**, **Not sent**, **Skipped**, **Paused**, **Not sent: automations paused**.

Tap a run to open its card: when, who scheduled it, the **Skip this time** and **Edit** buttons, and, under **⋮**, **Pause** and **See the device**.

On a phone, the week is shown as a list and the month shows icons only.

### Skip this time

**Skip this time** cancels the chosen run without touching the schedule: the next one will run as planned. **Don't skip** undoes it. Only one run at a time can be skipped per schedule.

### Conflicts

If two schedules send **different values to the same setting of the same device, at the same minute** (turn on and turn off at 7:00 AM, for example), the calendar flags them: each one's card says **At the same time as…** the other. It's up to you to move or delete one of them.

## Next

- If-then scenarios
- A device's page
- Kiwa can also suggest a schedule: you accept it before it's created.
