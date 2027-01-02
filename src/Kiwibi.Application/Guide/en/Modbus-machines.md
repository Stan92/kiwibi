# Connecting a Modbus machine

Cold rooms, pumps, meters, inverters: many machines speak **Modbus**. A small computer next to them, the **box**, reads their values and sends them to Kiwibi.

```mermaid
flowchart LR
  machine["The machine"] -- "RS485 or local network" --> box["The box<br/>(at your place)"]
  box -- "encrypted link" --> kiwibi["Kiwibi"]
```

**At first, Kiwibi only reads the machine**: it can't change any of its settings. You can then allow it to be controlled, setting by setting. There is no port to open on your router.

You need to be an administrator.

## What you need

- A small computer that is always on, with Docker: a 64-bit Raspberry Pi, for example.
- A USB to RS485 adapter, unless the machine is already on your network.
- The machine and, if possible, its manual.

> Inside an electrical cabinet, the wiring is a job for an electrician. Always turn off the machine's power before touching its wires.

## 1. Installing the box

Open **Help**, then **Modbus machine**: a short video shows the steps. The guide gives you the commands to copy one by one, from connecting the adapter to starting the box. The box then shows up in **Devices**, online.

One box can read several machines.

## 2. Adding the machine

In **Devices**, choose **Add**, then **Modbus machine**.

1. Say which box is connected to the machine, and how to reach it: **RS485 adapter** or **Local network**.
2. Its address and speed are written in its manual. If not, **Find its address and speed** tries them for you.
3. Search for its model in the library. If it is there, its values are ready to use.

## 3. Finding its values without the library

Tap **It isn't in the list**. There are two ways, and you can combine them:

- **Explore the machine**: Kiwibi keeps reading its registers and shows the ones that move. Put your hand on the sensor, open the door, turn on the pump: the right value rises to the top.
- **I have the manual**: type the number of a value. Kiwibi shows the possible readings; choose the one that looks like reality.

Once saved, the machine is a device like any other: charts, alerts, scenarios and Kiwa.

## Controlling the machine

Changing the target temperature of a cold room, stopping a pump: Kiwibi can also write to the machine, if you allow it.

> **A wrong order can damage a machine, or hurt someone.** Kiwibi is not a safety device: the emergency stop and the protections stay in the machine.

Three approvals are needed:

1. **The box**, on site: add the line `MACHINE_WRITES=true` to its `.env` file, then restart it with `docker compose up -d`. Kiwibi can't do it for you, on purpose.
2. **This machine**, in Kiwibi: on its page, open **More actions**, then **Control it**, and enter your password.
3. **Each command**, one by one: its name, the number written in the manual, and its **limits**. Nobody can go past them, and the box checks them again.

The commands are then on the machine's page. **Done** means the box read the machine again, and it kept the value.

Automations and Kiwa aren't allowed at first: tick them command by command. An automation changes a given setting once a minute at most, and Kiwa always asks for your approval.

To stop everything: **Stop controlling**, on the same page.

## During an Internet outage

The box keeps the measurements and sends them when the link comes back, even if it restarted in the meantime.

## Practicing without a machine

Three simulated machines, a cold room, a meter and a pump, start with Docker: [instructions](https://github.com/Stan92/kiwibi/tree/main/deploy/modbus-demo) (in French).

## If it stops answering

Its page tells you what to check, in order: the box, the machine's power, the wires, then the address and speed.

If the box is broken, connect another one, then open **More actions** and **Change box** on the machine's page. Its charts and automations stay.

## Next

- Device page
- Alerts
