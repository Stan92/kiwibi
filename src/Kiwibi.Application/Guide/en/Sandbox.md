# The sandbox and the demo account

No board yet? Kiwibi offers two ways to try it without hardware.

## The sandbox

The sandbox opens a personal **trial space**: a real Kiwibi account, with four **virtual boards** that behave like real ones. They send their readings and events, and obey the commands you send them. No board and no sign-up needed.

> The sandbox is a separate site, offered by the service that hosts Kiwibi. It only exists if that service has set it up.

### Opening a space

1. On the sandbox home page (**Try Kiwibi, with no board and no sign-up**), enter **your email address**, then **Get my link**.
2. Open the link you receive: it lasts **30 minutes**. The address is only used to send you that link, and to give you back your space if you return; it goes away with it.
3. Kiwibi prepares your space and its boards, then opens your trial space page.

Your space lasts **24 hours**. It's then deleted automatically, with everything in it. **Delete my space now** deletes it right away. The number of spaces open at once is limited: if the sandbox is full, come back later.

### What it contains

- **A living-room companion**: temperature, humidity, air quality, messages and drawings;
- **a watch**: radio, alarms, watch face and brightness;
- **a camera**: motion, people detected and photos;
- **a lamp gateway**: turn on, turn off, change color;
- ready-made **alerts**, a **schedule**, a **scenario** and **favorites**.

### Playing with the virtual boards

The space page shows one **sheet** per board, with the time left at the top. Each sheet shows what the real board would display: its state, the settings it received, its lamps, its readings and the **orders received** from Kiwibi.

You can handle it like a real one:

- **Make it happen**: trigger an event (a person in front of the camera, for example, with their photo);
- change a **reading**;
- **Unplug** then **Plug back in** the board: Kiwibi sees it disappear without warning;
- **Restart**;
- **Make it crash**: it comes back reporting a crash.

Then see what Kiwibi makes of it: Home page, alerts, Why offline?, fleet status…

### Opening Kiwibi

**Open Kiwibi** opens your space in Kiwibi, without a password. Everything there is real: Home page, readings, commands, alerts and automations. A command sent from Kiwibi reaches the virtual board right away.

A banner shows **Trial space** and the deletion date, with **Delete now**. In a trial space, some features are closed because they would let something out of the sandbox: wall screens, integrations, the **Notifications** and **Apps and AI** sections of "My account", adding users, support requests, support access. No email is sent from it. Kiwa can answer a limited number of questions per space, if the service allows it.

### "My board", for developers

Each space has a fifth device, **My board**, with no virtual board behind it: it waits for **your** program, a real board or an example from the [Kiwibi SDK](https://github.com/Stan92/kiwibi-esp-idf/wiki) (C++ for ESP32, Python, .NET, MicroPython).

The **My board** part of the space page gives:

- the **connection code**, to give to the SDK as is (it holds the server address, the ID and the key);
- the **ID and key separately**, if your program asks for them that way;
- a link to **the SDK and its examples**;
- a **live log** of every message going through: the description the board gives of itself (its readings, events and orders), its state, its readings, its events, Kiwibi's orders and the board's answers. An unreadable message (encrypted with another key, or not encrypted) or one refused by Kiwibi is flagged there, with the reason.

## The demo account

The demo account is a fully populated Kiwibi account, with its places, virtual boards, rules, a schedule, a scenario and favorites. It's meant for **presenting** Kiwibi.

- You get in through an **invitation**, sent by the person presenting it.
- A banner shows **Demo account · Reset every night.**
- Every night (4:00 AM, Paris time), everything that was changed goes back to its starting state. Invited people are removed at that point.

## Next

- First steps, once you have a real board
- [The Kiwibi SDK](https://github.com/Stan92/kiwibi-esp-idf/wiki)
