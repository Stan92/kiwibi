# Kiwa, the assistant

**Kiwa** answers your questions about your account in plain language: your places, your devices, their readings, what happened to them, your alerts and your automations. It can also prepare a command or an alert rule for you to accept or not, make you an Excel file, or send you an email.

Kiwa only exists if the account has an AI key: see The account's AI key below.

## Open the panel

Choose the **Assistant** bubble in the top bar. The panel opens on the right, whatever the page: you can check its answer without closing it.

The first time, Kiwa explains what it sends to the AI service. Read it, then choose **Got it**.

At the top of the panel:

- **+** starts a **new conversation**;
- the list opens **your conversations**, to resume or delete one. Only you can see them.

## Ask a question

Type your question, then press Enter or the send button. Three examples are offered at first, such as "Is anything unusual?".

Kiwa reads your account's data, then answers. Below its answer, **Check in Kiwibi** links lead to the pages its figures come from: a chart, a log, a list of alerts…

A few examples of what it can do:

- "Where was it coldest this week?"
- "What happened today?"
- "How many times did the door open yesterday?"
- "What will the weather be like at the cabin tomorrow?" (forecasts from [Open-Meteo](https://open-meteo.com/))
- "How does a scheduled command work?"

It does not answer questions unrelated to Kiwibi and your devices: it is not a search engine.

### Getting step-by-step help

"How do I add a wall screen?", "Where do I change my password?"… Kiwa reads the right page of this guide and gives you the steps, one per line. The link under the answer opens the full page.

### Speak instead of typing

The **Dictate** button (the microphone) fills in the question by voice. Dictation is the browser's own: not every browser has it, it asks for microphone access and often needs an Internet connection.

## Kiwa's suggestions

For an administrator or the super administrator, Kiwa can also **prepare** something. Nothing is sent without your approval, unless you chose to send without being asked: it shows a card, to accept or not.

### A command

"Water the greenhouse for a quarter of an hour", "set the volume to 40"… Kiwa prepares a **Suggested command** card: its title (the command's name and the device, in your language), the previous and the new value, and the duration if there is one.

- **Send** sends it. The card then follows its result.
- **Dismiss** sets it aside. A dismissed card keeps "before → after", so you can see what would have changed.

A command can also be planned for later: the card then becomes **Command to schedule**, with a **Schedule** button (see Scheduled commands).

Kiwa never suggests turning a board off, nor sending a drawing or a list of radio stations.

### An alert rule

"Let me know if the greenhouse goes above 30 °C"… The **Suggested alert rule** card describes the rule. **Create rule** creates it as is; **Edit** opens the rule's window so you can adjust it first; **Dismiss** sets it aside. Kiwa can likewise suggest editing, pausing, resuming or deleting an existing rule. See Alerts.

### A scene

"Which scenes do I have?", "Start movie night", "Good night every night at 11 PM"… Kiwa knows your scenes and prepares a card that says what would change. **Run the scene** runs it and shows the result; **Schedule** sets it for the time you asked. A scene always waits for your approval, even if your commands go out without it. Kiwa won't suggest one if any of its devices isn't **available to the assistant**, and doesn't create scenes.

### An automation

Kiwa can also prepare an "if… then" scenario, which controls a device, notifies someone in your own words, or both, and a scheduled command:

- "Let me know at night if the door opens";
- "Turn on the living room half an hour before sunset";
- "Turn on the hallway for 5 minutes when someone passes at night";
- "Turn on the fan above 80 °F, only if the window is closed";
- "Turn off the bedroom lights every night at 11 PM".

It knows your rooms by name, for alert rules too. It won't suggest a room if one of its lights isn't **available to the assistant**. To turn a room on or off right away, use the Home page.

You can also ask why a scenario didn't work: "Why didn't the lamp turn on last night?". Kiwa reads what happened and says what to change; it doesn't edit the scenario itself.

Type these sentences in the panel, or in the **Say what you want** field of the Find an idea window.

### Send without asking me

To save time, an administrator can let the commands they ask Kiwa for go out without approval.

1. Open **My account**, **Apps and AI** tab.
2. In the **Assistant** card, tick **Send the commands I ask the assistant for without asking me**.
3. Choose **Save**.

The card then shows as **Command sent automatically**. This only applies:

- to a command sent right away, to a device that is online and **available to the assistant**;
- never to a command that asks for confirmation;
- never to rules, schedules or scenarios, which always wait for your approval.

The super administrator can forbid it for the whole account: **Allow sending without approval** box, in the **Artificial intelligence** card.

When this choice is on (and allowed in the account), Kiwa's welcome no longer says it does nothing on its own: it warns that it can send a command without waiting for your approval, as you chose in "My account".

## An Excel file

"Make me an Excel file of the week"… Kiwa fills a workbook with what you can see in Kiwibi: one sheet per list asked for (events, devices, readings…). The rows come straight from Kiwibi, with your access rights: Kiwa does not write them itself.

Choose **Download**. Only you can download the file, and it is deleted after one day: after that, ask for it again.

## An email, to your own address only

"Email me this summary"… Kiwa can write to you, with the Excel file attached if you ask. It only writes **to your own address**: there is no recipient to choose.

## Write to the creator of Kiwibi

Kiwa also knows where it comes from: ask who created it, or how old it is.

If the Kiwibi you use allows it, you can write to its creator: "Write to your creator that I'd like a version for boats". Kiwa prepares a **Message** card: read it, then choose **Send** or **Ignore**. Nothing goes out without that button.

Your name and email address are attached to the message, so that the reply comes straight to you. Three messages a day at most; none from the sandbox or a demo account.

For a problem with your account or your boards, prefer a help request.

## Drawings

For a board that shows drawings (a screen, for example), the drawing window offers **Describe a drawing**: type or dictate "a cat asleep on a book", then **Draw**. Kiwa composes the drawing; **Change** edits it ("add two stars"), **Back to the previous drawing** undoes the change. The drawing only goes to the board when you send it yourself.

## Formal or informal

This choice only exists in French, where Kiwa says "tu" or "vous": it is offered in the **Assistant** card of **My account** only when Kiwibi is in French. In English, that card only holds the choice to send commands without being asked (see above), so it does not appear for a plain user. Kiwa answers in the Kiwibi language you have chosen.

## The account's AI key

Kiwa relies on an AI service: **Claude** (Anthropic) or **OpenAI**. The account's **super administrator** provides the key, and its use is billed by that service, on the account they opened there.

1. Create an API key with the service (platform.claude.com or platform.openai.com).
2. In Kiwibi, open **My account**, **Apps and AI** tab, **Artificial intelligence** card.
3. Paste the key into **API key**, then **Save**. Your password is asked again.

Kiwibi checks the key with the service, encrypts it and never shows it again: only its last four characters stay visible. **Replace** and **Remove** change it or forget it. Removing a key in Kiwibi does not revoke it with the service: delete it there too.

## Your own AI

If you don't want to send anything to Claude or OpenAI, Kiwa can use an AI service you choose: on a server of yours, or with a hosting company. It must speak like OpenAI, which Ollama, vLLM and Mistral do.

1. In the same card, click **Use your own AI**.
2. Give the **service address** (it often ends with `/v1`) and its key, if it requires one, then **Look for models**.
3. Choose a **model**, type your password, then **Test and save**. The test can take nearly a minute; none of your data is sent.

Once in use, **it is the only one that answers**. If it is down, Kiwa says so: your questions never go to Claude or OpenAI, even if their keys are saved. The **Dictate** button goes away too, because some browsers send the voice to their maker. To go back, click **Remove**.

If the test fails, Kiwibi says why:

| Message | What to do |
|---|---|
| The model lost the beginning of the text | Give it at least 32,000 tokens of context. With Ollama: `OLLAMA_CONTEXT_LENGTH=32768`, then restart it. |
| It can't call tools | Choose a model that can. With vLLM, start it with `--enable-auto-tool-choice` and `--tool-call-parser`. |
| It is too slow | A real graphics card is needed: each question sends about 20,000 tokens. |
| The server isn't answering | It must be reachable from the Internet, over `https://`, unless Kiwibi is installed at your site and this setting is allowed. |

With both keys, Kiwibi picks the service according to the need, and switches to the other if one refuses. Without a key, the **Assistant** button does not appear.

### The monthly cap

**Usage this month** gives the number of calls made to the service, out of a monthly cap set by whoever hosts Kiwibi (2,000 by default). A question often takes two or three calls. Once the cap is reached, Kiwa stops until the first day of the following month.

## What Kiwa sees, and what it doesn't

- Kiwa only sees **your account**, and only the places open to you. A simple user can learn the names and roles of the other members, not their addresses or sign-ins.
- It sends the AI service your question, the names of your places and devices, and the values it reads. It **never** sends your photos, your locations, your addresses or your keys. The names of the account's members are replaced by pseudonyms before leaving, then put back into its answer. For the weather, the place's location is rounded to about one kilometer.
- A device whose **Available to the assistant** box is unticked (the device's **Edit** window) is completely hidden from it.
- Data ticked **Keep “…” to myself** in the device's **Description** tab is never read by Kiwa. If it needs it, it says so and tells you where to open it. See the device page.
- Texts written by the board itself are only given to it after an administrator's approval.

## Next

- Search
- Alerts
- My account
