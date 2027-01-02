# Linking a LoRaWAN server

**LoRaWAN** sensors speak over long distances, to an antenna connected to a server: ChirpStack, Actility ThingPark or The Things Stack. Kiwibi links to that server, **just once**. Its sensors then show up by themselves, one after the other.

Your server, your antenna and your sensors stay as they are.

> Kiwibi's **Help** page has the same guide, **LoRaWAN sensors**, step by step and with a short video.

## What you need

- A LoRaWAN server that is already running, with its sensors: **ChirpStack 4**, **Actility ThingPark X** or **The Things Stack 3**.
- In that server, your sensors' **decoder** (sometimes called “codec” or “payload formatter”). Without it, they only send raw data, which Kiwibi cannot read.
- You need to be an administrator, and your Kiwibi must accept messages over HTTPS. The **A LoRaWAN server** choice only appears in that case.

## 1. Link it

1. In **Devices**, choose **Add**, then **A LoRaWAN server**.
2. Give it a name and a place, then **Continue**.
3. Choose your server at the top of the window: Kiwibi shows the steps, and what to copy.
4. The first message goes out when one of your sensors sends a reading. No need to wait in front of the screen.

> The password is shown only once. If you lose it, replace it on the server's page: **More actions**, then **Change password**. All its sensors are cut off until you copy the new one into it.

**With Actility, turn on “Strict Mode”.** Without it, anything sent during an outage is lost.

## 2. Its sensors show up by themselves

Each sensor appears under **To identify** with its first message, with the name it has in your server and its number (DevEUI).

1. Choose **Identify**, and say what each value means, as for an off-the-shelf sensor.
2. Several of the same model? **Identify all 12 together**: once is enough for all of them (how to do it).

### The next ones, automatically

Once one sensor is identified, the next ones of the same model can be accepted in one tap. You can also let them in by themselves: on the server's page, **More actions**, then **New sensors**.

- They must come from the same server, have the same model and send the same values. If anything differs, the sensor waits for your approval.
- You are notified of each one added.
- Your server must report the model: ChirpStack gives the name of the device profile; Actility and The Things Stack give the brand and model when they know them.

Don't need a sensor? **More actions**, then **Ignore this sensor**. If you delete it, it comes back with its next message.

A server can bring in 500 sensors at most.

## The time of the readings

Kiwibi places each reading at the time given by your server. After an outage, readings sent late therefore find their place on the chart, up to 30 days back.

## What Kiwibi does not do

- **Control** a LoRaWAN device: it only receives its readings.
- **Read raw data**, without a decoder.

## If nothing arrives

- **The format**: JSON, not Protobuf.
- **The header**: its name is `Authorization`, and its value starts with `Basic`. Copy all of it.
- **Are your sensors speaking?** Many send only once an hour. Look at their last message in your server.
- **Only one sensor is missing**: check that it is not **Ignored** under **To identify**.

## Next

- Adding an off-the-shelf sensor
- The device page
- Alerts
