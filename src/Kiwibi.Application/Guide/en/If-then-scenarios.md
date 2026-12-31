# If-then scenarios

A scenario links two devices: **if** something happens on one, **then** Kiwibi sends a command to another, or notifies someone. For example: "If the greenhouse goes above 30 °C, turn the watering on; and then, when it drops back below 27 °C, turn it off".

> **A scenario runs over the Internet.** Don't trust it with safety (gas, water, unattended heating): if the connection or the server goes down, it doesn't run.

Scenarios live in **Automations**, **Scenarios** tab. The **super administrator** and **administrators** create and edit them.

## Creating a scenario

1. In **Automations**, **Scenarios** tab, choose **New scenario**, or start from an example with Find an idea.
2. Give it a **name**.
3. Tap each step to set it up. The **+** button between two steps adds one: **Control a device**, **Notify someone**, **Ask first**, **Wait** or **Only if…**.

### When

The trigger: a **watched device** and what must happen to it. Choose the device first: Kiwibi then only offers what it can do. That means the readings and events its board describes, or that it has already sent (events from the last 90 days). A kind it doesn't allow is greyed out, with the reason below.

- **A reading** goes above or below a threshold;
- **An event** is reported by the board (door opened, person detected…);
- **A state**: a door is open, a light is on… Offered for a board that carries doors, lights or other items (see below);
- the device **goes offline** for at least N minutes;
- the device **comes back online** after being away for more than N minutes;
- **the house mode** changes, if the place uses modes.

The scenario runs **once** when this becomes true, then waits for it to stop before it can run again. At least one minute separates two runs.

#### A state: door open, light left on

1. **Watched state** and **When it is**: for example "Contact" and "Open".
2. **Watch**: one particular door, or **Any of them**.
3. **For at least (minutes)**: 0 to run as soon as the board reports it, 30 for "left open for half an hour".

- If the state is already true when you save, the scenario runs shortly after.
- While the board is offline, or doesn't know the state, nothing runs.
- A door opened and closed again almost at once may go unnoticed: Kiwibi only keeps the latest state.

### Only if… (optional)

One more condition: until it is met, nothing runs. Choose **A time**, **A device** or **The mode**; a scenario can combine them. **The mode** only appears if the place uses house modes.

#### A time

**Days**, and a time of day; outside them, nothing runs.

- **All day**.
- **Certain hours**: a range, which can cross midnight. From 18:00 to 07:00, the whole night counts for the day it starts on.
- **When it is dark**: from nightfall to dawn, all year round. The watched device's place must have a position on the map.

#### A device

What another device says when the scenario is about to run: "only if the window is closed", "only if it is below 20 °C outside".

1. **Which device?** Kiwibi only shows those with something to check.
2. **What should be checked?** One of its readings, or the state of one particular door or bulb.
3. **It must be**: the expected state, or above / below a value. **Right now** recalls the current value.

- Up to three conditions of this kind. **All** of them must be met.
- If Kiwibi doesn't know the answer (device offline, reading more than an hour old), nothing runs.
- **And then** doesn't depend on them: what was turned on will be turned off.
- If the checked device is deleted, the scenario is paused and its author is notified.

### Then

One to **eight steps**, commands or messages. They go out together, except after Wait. A device that is offline at that moment doesn't get its command later.

The **Device** list also shows a gateway's bulbs, one by one. **All the lights**, offered from two bulbs up, controls them all at once: the ones the gateway reports when the scenario runs, including any added since. An unreachable bulb doesn't hold up the others: the run is marked as failed and names it.

#### The lights in a room

If a place has lights, the step first asks **What?**: **A room** or **A device**.

1. With **A room**, tap the room, or **The whole home**.
2. Choose **Turn on** or **Turn off**. Kiwibi shows the lights concerned today.

- Kiwibi checks what is in the room **when the scenario runs**: a lamp added to it later will follow too.
- **Plugs and heating are left alone.**
- A light that can't be reached doesn't stop the others.
- If the room is deleted, the scenario is paused and its author is notified. You can choose another room in it.

#### Run a scene

A whole scene in one step, as it is when the scenario runs. An unreachable device doesn't stop the others; the run names it.

#### Notify someone

A message in your own words, received by email or as a notification depending on each person's choices.

1. **Who?** **Me**, **The whole place** (everyone who has access to it, including people who join later), or **Choose** people. Only those who have access to the watched device's place are offered.
2. **Message**: up to 200 characters. **+ device** and **+ time** add the device's name and the time of the run; **+ value** adds the reading that triggered the scenario.
3. **What will be received** shows the message as it will arrive.

The message waits for the end of each person's quiet hours.

> An alert rule notifies you with Kiwibi's own text. Use a scenario for your own words, to choose who is notified, or to be notified only at night.

#### Ask first

Kiwibi asks a question, and **the rest only happens if the answer is Yes**: "It's hot: shall I turn on the fan?".

1. **The question**, in your own words. **+ device** and **+ value** work as they do in a message.
2. **Who?** **Me**, or **Everyone at home**: the first answer then counts for everyone, and the others see who answered.
3. **Wait for an answer**: 5 minutes, 15 minutes or 1 hour.

- The question arrives on the phone or by email, depending on each person's choices, and on the Home page. It opens a page with two large buttons, which also says what will be done. You must be signed in to answer.
- **Without an answer, nothing is done.**
- When someone says Yes, **Only if…** is checked a second time: if it's no longer hot, nothing runs and Kiwibi says so.
- During their quiet hours, a person doesn't get the question. If nobody can receive it, the scenario stops there and its log says so.
- One question at most per scenario, and it isn't asked again while it is waiting. If you edit the scenario in the meantime, a Yes no longer does anything.

#### Change the house mode

The house goes to Home, Away, Night or Vacation. See House modes.

#### Wait

Let some time pass between two steps: "turn on, wait 5 minutes, turn off". Pick a duration, or **Other…** to give it in minutes.

- **If the trigger comes back during the wait, it restarts**: the hallway light won't turn off while someone is still there.
- Three waits at most per scenario, 24 hours in total. Something must follow a wait.
- While waiting, **Right now**, at the top of the **Automations** page, says what will happen and when. **Stop** cancels the rest.
- Once started, a wait runs to its end, even if you edit, suspend or delete the scenario, or pause everything.
- If Kiwibi was stopped at the time, the rest is done as soon as it is back, and the log notes the delay.

### And then… (optional, for a reading or a state)

When the trigger is a reading, **And then** adds a command or a message for the way back: when the same reading crosses a **second threshold**.

- For an "above 30" trigger, the second threshold is "drops back below" a **lower** value, for example 27. For "below", it's "rises back above" a higher value.
- That gap keeps the device from switching on and off endlessly around a single value.
- **And then** only runs if the scenario actually triggered before.

When the trigger is a **state**, there is no threshold to set: the command goes out when the state ends. For example: "When the door opens, turn on; when it closes, turn off". With **Any of them**, all the doors must be closed again.

### Check, then save

- **In plain words**, under the steps, reads the scenario back as a sentence. **To complete** lists what's missing.
- **Try it** says what would happen if the trigger came now: see below.
- The **Active** / **Paused** switch turns it on or off.
- Choose **Save**.

## Try it before trusting it

**Try it** controls no device and notifies nobody. It works even before saving.

The answer comes first: **Everything would run**, **It would run, but not completely** or **Nothing would run**, with the reason. Below it, every step: is the condition met, is the device online, who would get the message and with what text.

## What happened

Under the scenario, one line per run: **Everything went well**, or what went wrong. Tap it to see every step.

- **Didn't run**: the trigger came, but a condition or a pause held it back. This isn't a failure; the reason is given. Similar times within the same hour are grouped.
- **Why offline?** opens the connection help of the board that didn't answer.
- **Ask Kiwa** opens Kiwa with the question already written, if your account has an AI key.

## Pause everything

Guests, building work, a test: **Pause everything**, at the top right of the **Automations** page (**Pause** on a phone), stops scenarios and scheduled commands all at once.

1. **Where?** One place, or **All my places**.
2. Choose until when: **For one hour**, **Until morning** or **Until a date…** (30 days at most). A pause always has an end, so you can't forget it.

- A banner recalls it in **Automations** and on the Home page, with **Resume now**.
- **Alerts keep working.**
- Whatever has already started will finish: a valve opened before the pause will be closed.
- When the pause ends, past times and missed events are not caught up. A reading still beyond its threshold makes its scenario run.
- For a scenario, the watched device's place counts; for a schedule, the controlled device's place.

To stop a single scenario, choose **Pause** in its **⋮** button instead, in the list. **Try it** and moving it to the trash are there too.

## Safeguards

- At most 20 runs per hour: beyond that, Kiwibi pauses the scenario and notifies its author.
- A reading more than an hour old, or an event more than five minutes old, triggers nothing.
- An "offline" scenario can't send a command to the device that just disappeared.
- If its author loses access to the place, the scenario is paused and the place's administrators are notified. The reason shows in the list: "Paused by Kiwibi: …".
- Never turning a board off, a drawing or a station list. At most 30 scenarios per account.

Scenario messages arrive according to your choices for the **Automations** category (see Emails and notifications). A deleted scenario stays in the trash for 30 days.

> Kiwa can also suggest a scenario from a sentence. It creates it only once you agree; editing, pausing or deleting it is done here.

## Next

- Scheduled commands
- Alerts
