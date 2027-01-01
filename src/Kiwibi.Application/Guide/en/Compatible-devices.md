# Does my device work with Kiwibi?

Before you buy, or with the box already open, Kiwibi gives you the answer.

## Searching

1. Open **Help** in the menu.
2. Type the brand, the reference on the box, or what it is: “E2206”, “Shelly”, “IKEA bulb”.

The same search is at the top of the **Add** window on the “Devices” page: the device you tap opens the right place directly.

## The four answers

- **Tried**: someone got it working with Kiwibi.
- **Should work**: Kiwibi knows how it talks, but nobody has told us they tried it yet.
- **With a small computer**: same, but you also need a small always-on computer, such as a Raspberry Pi. A Zigbee device needs an antenna too.
- **Doesn't work**: its page says why and, when possible, what to use instead.

Tap a device to open its page: what you will get in Kiwibi, what else you need, and its guide.

## It is not in the list

It may still work. Kiwibi asks what its box or its settings say:

- **MQTT, Shelly or Tasmota**: Kiwibi waits for its messages, then helps you make sense of them. See Adding an off-the-shelf sensor.
- **Zigbee**: it describes itself. See Connecting Zigbee2MQTT.
- **Modbus or RS485**: Kiwibi explores the machine and shows what changes. See Connecting a Modbus machine.

If it only talks to its brand's app, Kiwibi can't receive anything from it. This is the case for almost all connected home appliances.

## Where the list comes from

Zigbee devices come from Zigbee2MQTT's open library, Modbus machines from the open mbmap library. The rest is kept by hand. Kiwibi only promises what it can read or control: a lock, for example, is always refused.
