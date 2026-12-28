# Desktop pets

A pet types along with you, follows the pointer with its eyes, reacts to clicks, and naps or goes for a walk while you are away. Under **Tools → Pet House** you choose one, see how each is doing, look after the snacks and change the settings.

- **Built in**: an owl, a green and a blue budgie, a hamster and a ginger cat.
- **Character**: the owl is gentle and minds your bedtime, the green budgie never stops talking, the blue one is a shy poet, the hamster is timid and greedy, and the cat is proud and sleepy. This shows in what they say, how much they talk, how soon they nap and how many pokes they take.
- **Pick it up**: drag it by its body. It gets a fright, hugs the pointer and dangles below it; back on the ground it checks its feet and sighs with relief. Dragging the keyboard just moves everything. Shaking makes it dizzy, picking it up again and again annoys it, and a pet that knows you well is not afraid.
- **Feed it**: right-click it and drag a snack to its mouth, or click the snack. Each pet has something it loves and something it will not eat, which you find out by offering. What it pushes away is not lost. There is always water.
- **Pet it**: move the pointer back and forth over it without a button.
- **How it feels**: food, water and mood show in its behaviour, and as bars in the Pet House. Only the pet on the desktop gets hungry and thirsty, slowly, and only while you use the computer. It never gets worse than “a little hungry”. The others rest and recover.
- **Friendship**: 5 stages split into 20 levels (1–4 Just met, 5–8 Acquainted, 9–12 Close, 13–16 Trusting, 17–20 Inseparable). Meeting each day, feeding, water, petting (counts every 30 min), greetings (30 min), gentle carrying (30 min), and spinning (30 min) raise friendship with **no daily gain cap**. Poking until annoyed, grabbing repeatedly, shaking sick, or over-offering reduces bond (poking is forgiven during the first 3 days together), **capped at −10 per day**; a reached level never drops back and absence never costs points. Click the friendship card to browse day by day, or click the date for a calendar.
- **Dizzy**: the daring green budgie, and any pet that trusts you, enjoys a whirl once every ten minutes. The others feel sick and are cross.
- **Reminders**: when it is hungry, thirsty or glum, it writes that in its diary. For a Windows notification as well, turn that on under Pet House → Pet settings and choose how often. Off by default.
- **AI quotas**: turn on “Let the pet keep an eye on it” on the AI Quotas page. When a quota falls to the line you set, the pet tells you which account it is, how much is left and when it resets, by default with a Windows notification as well. Off by default; when on, it checks in the background every 15 minutes, or every 5 when a quota gets close.
- **Goodbye**: when you close the app, it leaves in its own way, for 3 to 4 seconds. Click it or exit again to close at once. Skipped when Windows shuts down, and it can be turned off in the pet settings.
- **Fast typing**: it is amazed, and a record goes into its diary. Even faster, and it faints from watching; when it comes round it likes you more, finds a snack or is in high spirits (at most two rewards a day). It sees only the speed, not what you type.
- **Names**: “Names” in the Pet House sets its name and what it calls you. Its lines and its diary use both; leave it empty and it says “you”.
- **Diary**: each pet keeps one in its own words; what you did together, small events of the day and whatever goes through its head. The pages turn like those of a book, the newest one ends with what it thinks right now, the date opens a calendar to jump, and older months are archived automatically.
- **Pantry**: every pet has its own, stocked with what its kind eats (each snack restores 6%–30% fullness by calories, cap 20 per shelf, and snacks can be exchanged by value within or across pets): meat and insects for the owl, seeds, fruit and greens for the budgies, mostly grain and seeds for the hamster, fish and meat for the cat. The active pet gets 3 snacks the first time you meet on a day, 1–3 snacks every 3 hours (up to 2 missed drops accumulated), 1 for every 1500 keys typed, and 1 per finished typing test. Only the number of keys is counted. Everything is kept in `data/pet-care.json` and nothing is uploaded.
- **With a finger**: move sideways to stroke it, start upwards to lift it, tap for the buttons, press and hold for the panel. Tap a treat or drag it to the pet.
- **Move to the music**: off by default. About five seconds after music starts, the pet puts on headphones and dances. A few seconds later it guesses whether the song is cheerful, intense, calm, sentimental or sad, and moves and talks accordingly; the Pet House shows the guess. When the mood changes within a song, it follows step by step. It does not understand lyrics and is sometimes wrong; click the right mood in the Pet House or in the right-click panel, and it remembers the song (as a fingerprint, not by name). It only reads what the computer plays, never the microphone, and nothing is saved or uploaded.
- **Favourite songs**: every pet has its own list. While a song plays, click “It loves this one” in the Pet House or “It loves this song” in the right-click panel to add it; the Pet House also lists the songs and removes them. When one of them plays, the pet recognises it and dances with hearts; to a sad song it listens quietly. The first time each day strengthens the friendship and goes into the diary. The list holds the names of the songs, stays on this computer and is part of the pet’s backup. A song cannot be added if the player does not tell Windows its name.
- **Bedtime**: on by default. From 23:30 to 6:00 the pet sleeps in its nightcap, and only a good shake wakes it. While you are still up, it talks in its sleep now and then to send you to bed. Turn it off or change the times under Pet House → Pet settings.
- **Send me to bed**: off by default. When it is on and you have used the computer for half an hour within bedtime, the pet wakes with a start, flies across the screen and sends you to bed, then more and more often. “No more tonight” is in its right-click panel. It stays away in full screen.
- **Late nights**: half an hour of use within bedtime counts as a late night; a whole night without a break of 2 hours counts as an all-nighter. The numbers stay on this computer and can be reset.
- **Dreams and trips**: at night it dreams of what happened that day and writes it down in the morning. From a trip it may bring food, or come home wet from the rain.
- **A home of its own**: every pet lives in its own place in the Pet House, such as a big cage for the budgie or a cat tree by the window. Pets you made or got from others live in a little cabin. While a pet is on the desktop, or on your other computer, only a small wooden sign is left at home.
- **Decorations**: a home starts empty and fills up slowly, with at most one new thing a day, and nothing is ever lost. They come from days spent with you on the desktop, from the pet's habits (dancing, eating its favourite treat), from trips, and as presents from other pets it has met. Click **Decorations** below its name to see where each one comes from; grey ones are still to come. Earlier days with you count too.
- **Today's tasks**: up to three small tasks a day in the Pet House, such as making a backup. They tick themselves off, and the pet on the desktop gets a snack. Leaving them costs nothing.
- **Saved data**: in `data/pet-care.json`, with a daily copy in `data/pet-backups/` (the last 7 are kept). When the file cannot be read, the newest copy is used and Pet Home tells you.
- **Importing a pet with the same id**: keep both, or replace yours; the replaced one stays in `pets/replaced/`.
- **Right-click panel**: the six shortcuts in the middle are yours. Hold one to drag or remove it; search for a page or installed software and click + to add it.

## The pet follows you

When two computers are paired and both have **Pet follows you** turned on, one pet moves with you between them: type a few letters on the other computer and it flies, digs, or climbs over. You can also send it from its right-click menu or drag it past the edge of the screen. The chosen pet, names, diary, and habits stay the same on both, and progress made while disconnected is merged afterwards. The first time, choose which pets to keep; a pet you have on both computers can be put together. See [My devices](My-Devices).

## Listening together

With **Listen together** turned on at both computers, music on one makes the pet on the other dance to the beat. It also says which song is playing there. Beat, tempo, mood, energy, title, and artist are sent, never sound. Favourite songs are not recognised from the other computer. See [My devices](My-Devices).

## Make your own

A pet is one `.pet.json` text file. You do not need to program: the app takes care of the movements, the typing, the music and the trips. You draw the pet and write its lines.

1. In the Pet House, open **Make and share**, click **Copy a pet…** and choose the one closest to your idea.
2. Open the new file in a text editor. Every save shows at once, on the page and on the desktop.
3. If something is wrong, the page names the place, for example `parts.body[2].fill is not a colour`.

The smallest example:

```json
{
  "format": 1,
  "id": "my-pet",
  "version": "1.0.0",
  "author": "Your name",
  "license": "CC BY 4.0",
  "name": { "zh": "团子", "en": "Dumpling" },
  "eyes": { "left": [82, 66], "size": 24, "lid": "#F4D9C6", "dark": "#2B2B2B" },
  "arm": { "fill": "#EAC4AB" },
  "parts": {
    "body": [ { "oval": [110, 90, 130, 126], "fill": "#F4D9C6", "stroke": "#FFFFFF", "width": 3 } ],
    "pupils": [ { "oval": [82, 66, 22, 24], "fill": "#2B2B2B", "mirror": true } ]
  },
  "lines": { "hello": { "zh": ["你好呀！"], "en": ["Hello!"] } }
}
```

### The drawing area

It is 220 wide and 176 high, with (0, 0) at the top left and the middle at x = 110. The body takes about x 44–176 and y 14–155; the feet stand at y = 163. At the desk, the keyboard hides everything below y = 130. The arms start at (56, 106) and (164, 106), so there has to be some body there. For a small pet, move the shoulders inwards with `arm.shoulder`; the built-in budgies show how.

### Shapes

| Field | Meaning |
|---|---|
| `path` | An SVG path (`M L C Q A Z` …), for example exported from Figma or Inkscape |
| `oval` | An ellipse instead of a path: `[centre x, centre y, width, height]` |
| `fill` / `stroke` | Colours as `#RRGGBB` or `#AARRGGBB` |
| `width` | Width of the stroke, 3 if left out |
| `mirror` | `true` draws a mirrored copy on the other side |

A white outline of 3 around the body keeps the pet visible on dark wallpapers.

### Parts

`parts` are drawn from back to front in this order. Only `body` and `pupils` are required.

| Part | Notes |
|---|---|
| `tail` | Swings. Written as `{ "pivot": [x, y], "swing": degrees, "shapes": [ … ] }` |
| `foot` | The left foot; the right one is mirrored. Only visible on trips |
| `ear` | The left ear; the right one is mirrored. Written like `tail` |
| `body` | Body and markings |
| `eyes` | What does not move, such as the white of the eyes |
| `pupils` | What follows the pointer; draw both sides |
| `eyesClosed`, `eyesHappy`, `brows` | Drawn by the app if left out |
| `cheeks` | Blush, shown when happy or angry |
| `mouthOpen`, `mouth` | The open mouth (grows in a yawn) and the usual one |
| `mouthSad` | The mouth during sad music; `mouth` if left out |
| `front` | On top of everything, such as a nose or whiskers |

### Other fields

| Field | Notes |
|---|---|
| `id` | 3 to 32 lowercase letters, digits and hyphens; the file is called `<id>.pet.json` |
| `flies` | `true` for a pet that flies out and home; otherwise it jumps down, runs and leaps back |
| `crosses` | How it goes to the other computer: `fly`, `dig` (a tunnel), `climb` or `run`. Without it, a pet that flies uses `fly` and any other `run`. Needs v2.0.0 |
| `callHomeItems` | What it brings when called back, one for each `callHome` line: `button`, `leaf`, `crumb`, or `null` for nothing. Needs v2.0.0 |
| `farewell` | How it leaves when the app closes: `wave` (default), `nightcap` (puts it on and flies off), `loop` (a somersault), `drift` (like a feather), `hoard` (sneaks off with its food), `aloof` (struts away, then looks back). `nightcap`, `loop` and `drift` suit a pet that flies |
| `about` | The character in one line per language, up to 60 characters |
| `temper` | How it behaves, see below |
| `eyes.left` / `eyes.size` | Centre and diameter of the left eye, used for blinking and dizzy eyes |
| `eyes.look` | How far the pupils move, 5 if left out |
| `eyes.lid` / `eyes.dark` / `eyes.line` | Colours of the lids, of dizzy eyes and brows, and of closed eyes |
| `arm.fill` / `stroke` / `hand` / `marks` | Colours of the arm, its outline, the hand and bars across; the last three are optional |
| `arm.width` / `arm.bulge` | Thickness (19; the length follows it), and how much it bulges like a wing, 0 to 1.5 (1) |
| `arm.shoulder` | Middle of the left shoulder, `[56, 106]` if left out; the right one is mirrored |
| `arm.rest` | Where the left hand is while standing, `[44, 142]` if left out |
| `head.top` / `head.side` | Top of the head and place of the left ear, for the headphones |

### Character

The numbers in `temper` go from 0.5 to 2. An average pet has 1, which is also used for what you leave out.

| Field | A higher number means |
|---|---|
| `chatty` | It talks more often by itself |
| `playful` | More antics, wilder dancing |
| `sleepy` | It naps sooner and longer |
| `patience` | It takes more clicks to annoy, and its mood changes less |
| `appetite` | It is hungry again sooner |
| `likes` | Favourite antics: `lookAround`, `yawn`, `stretch`, `hum`, `dance` |

For example: `"temper": { "chatty": 0.8, "sleepy": 2, "patience": 0.6, "likes": ["yawn", "stretch"] }`

### What it eats

`menu` lists 3 to 6 foods that an animal of its kind really eats; its pantry holds only these, and the first one is the picture for food in general. `habit` describes its diet in a sentence of up to 160 characters per language. `tastes` names what it loves and what it will not eat, both from the menu, and both may be empty.

`"menu": ["fish", "chicken", "shrimp"], "tastes": { "loves": ["fish"], "dislikes": [] }, "habit": { "en": "Cannot do without animal protein." }`

- Meat and fish: `meat`, `chicken`, `fish`, `shrimp`, `can`
- Insects: `cricket`, `moth`, `mealworm`
- Grain and seeds: `millet`, `corn`, `seeds`, `nut`
- Fruit and plants: `greens`, `carrot`, `broccoli`, `apple`, `berry`, `catGrass`
- Other: `cookie`

Without `menu` it gets cookies, strawberries, greens, corn and peanuts. Without `tastes`, the app derives one favourite and one dislike from the `id`, always the same.

### Lines

`lines` are grouped by occasion, with up to 20 lines of up to 80 characters per language. With two or more lines for an occasion, the pet says only yours; occasions you leave out use the common lines.

`hello`, `giggle` (tickled), `annoyed`, `dizzy`, `wake`, `busy` (typing), `forgive`, `night`, `bedtime` (sending you to bed; `{time}` becomes the current time), `caps` (Caps Lock), `spin` (pointer circling), `bored`, `dream`, `leave`, `trip`, `found`, `back`, `music`, `musichappy`, `musicwild` (intense), `musiccalm`, `musictender` (sentimental), `musicsad`, `musicover`, `lifted` (picked up), `landed`, `meal`, `treat` (its favourite), `yuck` (dislikes it), `full`, `drink`, `stroked`, `hungry`, `thirsty`, `glum`, `whee` (enjoying a whirl), `fast` (you type fast; `{speed}` becomes the speed), `faint` (you type so fast that it keels over; `{speed}` works here too), `song` (one of its favourite songs plays), `bye` (the app closes), `quotalow` (an AI quota runs low), `quotagone` (it is used up), `quotaback` (it is back; the app adds the account, the numbers and the reset time), `gotobed` (flies about to send you to bed; `{time}` works here too), `woken` (shaken awake at bedtime). Those from `lifted` on need a version after 1.6.3; earlier ones refuse a file that contains them; `faint` needs v1.12.0.

Between two computers (v2.0.0 or later): `carryLift` (picked up to be moved), `carryEdge` (squeezing through the edge of the screen), `carryThrough` (out on the other side), `carryDrop` (put down there), `sendGo` (sent to the other computer), `sendArrive`, `callHurry` (hears you calling), `callHome` (back again), `carryAgain` (moved back and forth in a short time), `wayClosed` (the other computer is offline).

Two more placeholders work in every line and diary text: `{user}` is what the pet calls the user, `{me}` its own name. If the user has not set a name, an address such as `Hello, {user}!` is simply left out. They need v1.12.0; earlier versions show them as they are.

### Diary

`diary` holds what the pet writes about itself, in the first person: one text (or an array of texts) of up to 200 characters per language. What is missing uses the common texts. For example: `"diary": { "met": { "en": "Acquired a new servant today." } }`

- Things that happened: `met`, `firstLift` (picked up), `firstStroke`, `firstDrink`, `loves`, `dislikes`, `firstTry` (tasting a snack for the first time), `mealGood` (a good regular meal), `boredOfFood` (same snack several days in a row), `missedFav` (missing its favourite after days without it), `levelUp` (a new level), `woken` (shaken awake at bedtime), `bondKnown`, `bondClose`, `bondTrusting`, `bondInseparable` (closer friends), `days`. In food entries, `{0}` becomes the snack; in `days`, the number of days.
- What was on its mind that day: `hungry`, `thirsty`, `glum`, `annoyed`, `stuffed` (offered more although full), `dizzy`, `ride` (enjoyed being whirled), `typing` (your typing record; `{0}` becomes the speed), `fainted` (keeled over from watching you type; `{0}` as well).
- Everyday things, at most once a day: `petted`, `greeted` (you clicked it), `carried` (moved to another place), `drank`, `musing` (whatever goes through its head), `incident` (a small event of the day), `song` (a favourite song played; `{0}` becomes its name). Several texts for `musing` and `incident` are worth the effort: they come up to four times a day. These and `fainted` need v1.12.0.
- While it is asleep or out: `dream` (a dream of the night, written in the morning), `outing` (what happened on a trip). `{0}` becomes the dream or the event, told in the common words.
- What it thinks right now: `thoughtHungry`, `thoughtThirsty`, `thoughtGlum`, `thoughtHappy`, `thoughtFine`, `thoughtResting` (another pet is out).
- A new decoration in its home: `homePiece`; `{0}` becomes the name of the decoration (v2.0.0 or later).
- Between two computers (v2.0.0 or later): `crossCarried` (dragged across), `crossSent`, `crossCalled` (called back), `crossFirst` (the first visit), `crossMany` (many moves in one day). `{0}` becomes the name of that computer, and at most two are written a day. Its thoughts are `thoughtCarried` (just moved), `thoughtLeaving`, `thoughtNewDesk` (just arrived) and `thoughtMissing` (misses the other computer).

## Share it

1. Make sure you drew the pet yourself or its license allows sharing. Please do not use characters from games, films or comics.
2. Fill in `author` and `license` (for example `CC BY 4.0`), and give at least an English `name`.
3. Put the file into the folder `pets/` of the repository, add its name to `pets` in `pets/index.json`, and open a pull request with a screenshot.

The file is checked automatically. Once accepted, everyone finds it in the Pet House under **Made by others**.
