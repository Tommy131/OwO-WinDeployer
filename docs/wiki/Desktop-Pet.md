# Desktop pets

A pet types along with you, follows the pointer with its eyes, reacts to clicks, and naps or goes for a walk while you are away. Under **Tools → Pet House** you choose one, see how each is doing, look after the snacks and change the settings.

- **Built in**: an owl, a green and a blue budgie, a hamster and a ginger cat.
- **Character**: the owl is gentle and minds your bedtime, the green budgie never stops talking, the blue one is a shy poet, the hamster is timid and greedy, and the cat is proud and sleepy. This shows in what they say, how much they talk, how soon they nap and how many pokes they take.
- **Pick it up**: drag it by its body. It gets a fright, hugs the pointer and dangles below it; back on the ground it checks its feet and sighs with relief. Dragging the keyboard just moves everything. Shaking makes it dizzy, picking it up again and again annoys it, and a pet that knows you well is not afraid.
- **Feed it**: right-click it and drag a snack to its mouth, or click the snack. Each pet has something it loves and something it will not eat, which you find out by offering. What it pushes away is not lost. There is always water.
- **Pet it**: move the pointer back and forth over it without a button.
- **How it feels**: food, water and mood show in its behaviour, and as bars in the Pet House. Only the pet on the desktop gets hungry and thirsty, slowly, and only while you use the computer. It never gets worse than “a little hungry”. The others rest and recover.
- **Friendship**: feeding, water and petting bring you closer, up to a daily limit, and it never goes down. Each pet has its own, and a diary in its own words with a page for each day.
- **Pantry**: shared by all pets. You get 3 snacks the first time you meet on a day, 1 for every 1500 keys typed with the pet beside you, and 1 for each typing test. Only the number of keys is counted. Everything is kept in `data/pet-care.json` and nothing is uploaded.
- **Move to the music**: off by default. About five seconds after music starts, the pet puts on headphones and dances. A few seconds later it guesses whether the song is cheerful, intense, calm, sentimental or sad, and moves and talks accordingly; the Pet House shows the guess. It does not understand lyrics and is sometimes wrong; click the right mood in the Pet House or in the right-click panel, and it remembers the song (as a fingerprint, not by name). It only reads what the computer plays, never the microphone, and nothing is saved or uploaded.
- **Bedtime**: on by default. From 23:30 to 6:00 the pet sleeps in its nightcap and nothing wakes it. While you are still up, it talks in its sleep now and then to send you to bed. Turn it off or change the times under Pet House → Pet settings.
- **Right-click panel**: the six shortcuts in the middle are yours. Hold one to drag or remove it; search for a page or installed software and click + to add it.

## Make your own

A pet is one `.pet.json` text file. You do not need to program: the app takes care of the movements, the typing, the music and the trips. You draw the pet and write its lines.

1. In the Pet House, pick the pet closest to your idea and click **Copy to edit**.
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

### Tastes

`tastes` lists what it loves and what it will not eat; both may be left out or empty: `"tastes": { "loves": ["fish"], "dislikes": ["greens"] }`. There are `seeds`, `berry`, `fish`, `greens` and `cookie`. Without the field, the app derives one favourite and one dislike from the `id`, always the same.

### Lines

`lines` are grouped by occasion, with up to 20 lines of up to 80 characters per language. With two or more lines for an occasion, the pet says only yours; occasions you leave out use the common lines.

`hello`, `giggle` (tickled), `annoyed`, `dizzy`, `wake`, `busy` (typing), `forgive`, `night`, `bedtime` (sending you to bed; `{time}` becomes the current time), `caps` (Caps Lock), `spin` (pointer circling), `bored`, `dream`, `leave`, `trip`, `found`, `back`, `music`, `musichappy`, `musicwild` (intense), `musiccalm`, `musictender` (sentimental), `musicsad`, `musicover`, `lifted` (picked up), `landed`, `meal`, `treat` (its favourite), `yuck` (dislikes it), `full`, `drink`, `stroked`, `hungry`, `thirsty`. The last ten need a version after 1.6.3; earlier ones refuse a file that contains them.

### Diary

`diary` holds what the pet writes about itself, in the first person: one text of up to 200 characters per language. What is missing uses the common texts. For example: `"diary": { "met": { "en": "Acquired a new servant today." } }`

- Things that happened: `met`, `firstLift` (picked up), `firstStroke`, `firstDrink`, `loves`, `dislikes`, `bondKnown`, `bondClose`, `bondTrusting`, `bondInseparable` (closer friends), `days`. In `loves` and `dislikes`, `{0}` becomes the snack; in `days`, the number of days.
- What it thinks right now: `thoughtHungry`, `thoughtThirsty`, `thoughtGlum`, `thoughtHappy`, `thoughtFine`, `thoughtResting` (another pet is out).

## Share it

1. Make sure you drew the pet yourself or its license allows sharing. Please do not use characters from games, films or comics.
2. Fill in `author` and `license` (for example `CC BY 4.0`), and give at least an English `name`.
3. Put the file into the folder `pets/` of the repository, add its name to `pets` in `pets/index.json`, and open a pull request with a screenshot.

The file is checked automatically. Once accepted, everyone finds it in the Pet House under **Made by others**.
