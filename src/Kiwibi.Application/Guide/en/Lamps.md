# A gateway's bulbs

Some boards measure nothing themselves: they act as a **gateway** to other objects. A Zigbee gateway, for example, controls smart bulbs. In Kiwibi, these objects are called **elements**: each bulb has its own card on the gateway's page, in the **Commands** tab.

> The block's name ("Bulbs"…), the add button and the settings offered come from the gateway itself. This page describes a bulb gateway; another gateway may name things differently.

## What a bulb's card shows

- A **circle** in the color the bulb is giving right now, empty when it is off.
- Its **name**, and its state in a few words ("On · 70%"…).
- A **switch** to turn it on or off.
- The settings the gateway announces for it:
  - **brightness**, with a slider;
  - **white** (from warm to cool), with a slider;
  - **color**: a swatch opens a small window with six colors (Orange, Red, Yellow, Green, Blue, Purple), or **Or another one** to pick any color. It closes with a click outside or with Esc.

White and color do not add up: the setting you touch switches the bulb to that mode. The other one stays usable, but grayed out.

Bulb cards sit side by side, three per row at most on a large screen.

## All at once

Next to the title, **Turn all on** and **Turn all off** control all the gateway's bulbs. An unreachable bulb is left out. A single message says when it's done; it names the ones it didn't work for.

## "awaiting confirmation"

A Zigbee bulb takes a few seconds to confirm an order. So you don't have to wait, Kiwibi shows the new state at once, followed by **· awaiting confirmation**. The label disappears as soon as the bulb answers. If it refuses or doesn't answer, the screen goes back to the previous state.

## An unreachable bulb

If the gateway can no longer reach a bulb (switched off at the wall, or too far away), its card reads **Unreachable** and shows its last known state. Its sliders and color are no longer offered until it comes back.

## Add, rename, remove a bulb

- The add button is next to the block's title; its name comes from the gateway. A window asks for confirmation, with the gateway's explanations (often: put the bulb in pairing mode). The new bulb appears once the gateway has found it.
- A bulb's **⋮** menu offers, depending on what the gateway can do, **Rename** and removing it. The name is stored by the gateway, which limits its length: a name with accented letters may come back a little shorter.

These buttons are reserved for administrators and the super administrator. A simple user sees the bulbs' state without being able to control them.

## Replace a bulb

A bulb burned out? The new one can take its place everywhere, with nothing to redo.

1. First add the new bulb to the gateway.
2. In the old bulb's **⋮** menu, choose **Replace…**.
3. Choose which one takes its place. A bulb that nothing uses yet is suggested first. **Switch for 3 seconds, to check** turns it on or off, then puts it back as it was.
4. The window says **what will follow**: its room, scenes, automations, scheduled commands, alerts, favorites, wall screens and guest access. If the new one can't do everything (color, for example), it's written there beforehand.
5. Tap **Replace**.

The new bulb also takes the old one's name, if the gateway can rename. The old one stays in the list as long as the gateway reports it: remove it afterwards from its menu. The log keeps what happened with it.

## Favorites and limited time

- In a bulb's **⋮** menu, **Add to favorites** puts it on your Home page, with its switch.
- In the same menu, **For a while…** turns it on (or changes its color) for a chosen time, then Kiwibi restores the previous state. See the device page.

## Controlling bulbs automatically

- At a given time: a scheduled command, for one bulb or for **All the lights**.
- When something happens: a scenario. A bulb can also be the trigger, for example "left on for 30 minutes".

## The assistant and bulbs

By default, the bulbs' state is **confidential**: the Kiwa assistant knows their names, not their state. To open it up, untick the data in the gateway's **Description** tab.

## Next

- The device page
- Kiwa, the assistant
