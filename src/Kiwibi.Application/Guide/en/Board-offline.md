# Why is my board offline?

When a device is **offline**, its page starts with the **Why offline?** box. Kiwibi says there what it knows about the outage, the most likely cause, and what to do. The **Devices** list also shows that cause under "Offline".

## What Kiwibi looks at

Kiwibi cross-checks two sources:

- **What the server sees**: refused connection attempts (a key Kiwibi doesn't know), the last message received, "Turn off" or "Restart" orders sent just before, the last battery level and Wi-Fi signal reported, the reason for the last restart.
- **What the board saw** (boards with an up-to-date Kiwibi SDK): when it reconnects, the board says which error kept it from coming back sooner, and how many times. The device's log writes it down, for example "Before coming back: Wi-Fi password refused (37 times)".

**What Kiwibi knows**, at the bottom of the box, unfolds those facts: last message, refused connections, battery, Wi-Fi, error seen by the board.

## The causes

From the most certain to the least:

| Cause | What it means |
|---|---|
| **Board not linked** | Its key was removed: it can no longer connect. |
| **Key refused** | The board is trying, but with a key Kiwibi doesn't know, often an old one. |
| **Never connected** | Kiwibi has never received a message from this board, nor seen it try to connect. |
| **Turned off from Kiwibi** | A "Turn off" order was sent to it just before it disappeared. |
| **Not back after a restart** | A "Restart" order was sent to it, and it didn't come back. |
| **Battery probably empty** | Its battery was low at its last reading. |
| **Power supply too weak** | It restarted recently because its voltage was too low. |
| **Weak Wi-Fi** | Its Wi-Fi signal was weak before the outage. |
| **Wi-Fi network not found**, **Wi-Fi password refused**, **No network address**, **Server not found**, **Encrypted link refused**, **Server unreachable** | The error the board saw before its last connection: it may have come back. |
| **Disconnected, cause unknown** | The board stopped showing up, without announcing anything first. |

The first cause found is shown; the others appear under **Also seen**.

## What to do

The box gives the advice for the cause found: check the power supply, the Wi-Fi (a 2.4 GHz network, with the right password), move the board closer to the router, change the cable or charger, enter the connection code again in the board's web page…

- If the connection code was lost, **Change the key** creates a new code (the old one stops working). For a board that isn't linked, the button is called **Link a board**. These buttons and this advice are only shown to administrators and the super administrator.
- **Write to support** opens a request with the device and subject already chosen: see My data and help.

## The board is broken: replace it

A new board can take the old one's place. Everything is kept: history, place, room, favorites, alerts and automations. Reserved for administrators and the super administrator.

1. On the device's page, open **More actions** > **Replace the board**. The same button is in the "Why offline?" box.
2. Read what is kept, then **Continue**. The old board will no longer be able to connect.
3. Copy the new connection code into the new board's web page.
4. When it connects, Kiwibi compares the two. If the new one can't do everything, the page lists what will no longer work, with a link to each item.
5. Kiwibi also offers to put the old board's settings back. Nothing is sent without your agreement.

## Fleet status

To spot fragile boards at a glance, even when online, open **Manage** > **Fleet status** in the menu.

Over the last 7 days, a board is:

- **To watch** if it drops out too often (for example 5 outages in 24 h or 10 in 7 days), if it's online less than 90% of the time, if it crashed several times, if its Wi-Fi is weak, or if its program or SDK is older than the latest known one;
- a **Problem** if it has been offline for too long (24 h) or its battery is low (below 20%);
- **Good** otherwise.

The exact thresholds are written at the top of the page: they're the same for every account and set by the Kiwibi team. The **All places** filter narrows the list to one place.

## Next

- First steps, to link a board
- A device's page
- Alerts, to be notified of an outage
