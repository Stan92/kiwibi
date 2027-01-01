# Adding an off-the-shelf sensor

A sensor bought in a store can send its measurements to Kiwibi, with nothing to program. It then becomes a device like any other: charts, alerts, scenarios.

Do you have **Zigbee** devices instead? See Connecting Zigbee2MQTT.

## What you need

A sensor that can send its data **over MQTT, with an encrypted connection (TLS)**. Its manual or its app will say so. Without both, it cannot connect.

You need to be an administrator, and your Kiwibi must accept off-the-shelf sensors. The **An off-the-shelf sensor** choice only appears in that case.

## 1. Create its access

1. In **Devices**, choose **Add**, then **An off-the-shelf sensor**.
2. Give it a name and a place.
3. Kiwibi shows four values: server, port, username and password. Copy them into the sensor's app, in its MQTT section.
4. In that section, choose the encrypted connection (TLS), **with certificate verification**.

> The password is shown only once. If you lose it, replace it with **Change password**. It works for this sensor only: a sensor that is stolen or sold gives access to nothing else.

A battery-powered sensor can take several minutes to speak. Press its button to wake it up. No need to wait in front of the screen: its messages are kept for 7 days.

## 2. Say what its messages mean

Every brand writes in its own way. So Kiwibi shows what it received, and asks you once what it is.

1. In **Devices**, open **To identify**.
2. Choose **Identify** next to the sensor.
3. For each value, say what it measures. Kiwibi suggests an answer when it can guess, and tells you when it is not sure.
4. Leave out whatever you don't need.
5. Look at the preview, then save.

For the next identical sensor, these settings are suggested right away.

**The sensor hasn't arrived yet?** Paste a sample message found in its manual: it is read as if the sensor had sent it.

## Control a plug

A **Shelly** or **Tasmota** plug can also be turned on and off from Kiwibi. At first it only sends its measurements: you are the one who allows it, plug by plug.

1. In **To identify**, keep the value that says whether it is running.
2. Open its page, **States** tab, then choose **Allow control**.
3. The plug reconnects by itself. A switch appears under **Commands**.

> **Don't allow it for anything that must never lose power**: a freezer, a heater, a medical device.

The plug is then controlled like any other, including in scenarios, scenes and scheduled commands. Kiwibi says a command is done when the plug announces its new state, and not before.

To go back: **More actions**, then **Stop controlling**. Its measurements keep coming in.

No button? Kiwibi can't control this model, or the “running” value was left out.

## Silent, not offline

A battery-powered sensor sleeps most of the time, and does not say when it stops. Kiwibi calls it **silent** when it has sent nothing for a while. You can set this delay on its page. An “offline” alert is then sent, if you have one.

## If nothing arrives

- **The password**: copy it without spaces, or change it.
- **TLS**: without an encrypted connection, the sensor is refused.
- **The port**: the one given by Kiwibi, not 1883.
- **Raw data**: some sensors send data with no names or text. Kiwibi cannot read it yet.

## Next

- The device page
- Alerts
- Connecting Zigbee2MQTT
