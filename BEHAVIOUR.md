# What the core does

Every behaviour shared by AutoPalace, AutoOrthos, AutoHeaven and AutoPilgrim, in short. "The exit" is the Cairn, Beacon or
Pylon of Passage. What belongs to one dungeon (when each pomander or stone is used, boss tactics, special monsters) is in
that plugin. The numbers are the ones in the code. Each section below is one message in the Discord channel, edited when
this file changes.

## 1. Who does what

- VBM fights, dodges what it knows and walks to monsters. Mapping the Realm walks routes (vnavmesh still can, for those who only have that). Palantir gives the spots where a trap can be.
- The core decides what happens next. For short moments it stops VBM to walk or act itself, then hands back.
- Each floor gets a play style, from only opening the exit to three monsters at a time. It's the safest one proven so far. A faster one is tried only after a floor that went well, at 80% HP or more.
- From floor 51 the styles that pull two or three at a time aren't picked. Tank packs have their own rule (section 4).
- Monsters that hurt us before, or that the bestiary flags, switch the floor to careful play.
- If something else keeps switching VBM off, it's switched back on and you're told.
- "Stop after this set" finishes the set first. After a plugin update the run picks up where it was.

## 2. The clock

- Every set has 60 minutes. Each floor has a time budget, tighter on deep floors and when the boss ahead usually takes long.
- Behind the budget, or slower than other players' pace allows (where that pace fills the hour, only once a floor has taken longer than theirs): only what opens the exit, then out.
- Three minutes on one floor: only what opens the exit, then straight there.
- Nothing left to fight and every way on passes possible traps: up to six at 90% HP or more. More than that, another room is tried a few seconds later, and then any way will do.
- A Mazeroot shows the traps like a Sight: from then on only those are walked round, and no Sight is spent on that floor.
- Two minutes around the same spot with every careful way refused: straight on, possible traps or not.
- Sprint is used between fights. Bard, Machinist and Dancer use Peloton while Sprint is on cooldown.

## 3. Finding monsters and pulling

- Damage dealers kill what they meet until the exit opens. Once it's open, nothing new is attacked.
- Tanks and healers: a monster nearer the exit's room comes before the closest one, if it's on its own and at most 30 yalms farther. From 75% HP (90% for tanks taking packs) and with time in hand. A dangerous one only when the closest is dangerous too.
- Monsters that blow up as they die (Orthos Gelato) count as killed about 2 seconds later. With the exit closed, its count at 5 of 11 or more and nothing else on us, no new fight starts until then.
- A monster with three or more in its group, or a coffer with two or more asleep around it: they're pulled out one by one from range, then backed away from. While the game says the monster is out of sight, we walk on until it shows. If it refuses the shot all the same, we step 5 yalms closer than we stood and try again.
- Of two or more asleep together, the one that hits much harder is pulled out first, while HP and defensives are at their best.
- Not for tanks: a monster walking about in the same room as those asleep is pulled first, or it joins the fight halfway. Once a shot has gone at another one, that one is kept.
- Mimics are pulled one at a time from range when others sleep next to them, by tanks too.
- Where two at once are too much, pairs are split as well: deep floors for damage dealers, all of Eureka Orthos, and any floor without items or without natural HP regen.
- Too close to pull only one: a few steps back first, well clear of the others or, with no such spot, just out of their reach. In a crowd of four or more, when one can't be pulled out, two others of it are tried. When VBM doesn't open on it within 2.5 seconds, a ranged job sends its first shot itself. If the pull fails, we don't walk into the group instead (tanks taking packs do).
- Pilgrim's Traverse 76-79 and 86-89: Forgiven Corruption and Invoked Baal cast an attack that kills from 45 yalms while nobody fights them. We hide behind a wall from it, from both if two cast at once. With no cover in reach the caster is pulled, which ends it.
- Nothing left to fight in sight, the exit still closed and nobody moving for five seconds: on to another room at once. On that walk we stop as soon as a monster to fight is in sight within 25 yalms, and the usual pull starts from there. With the map hidden, one we avoid is walked past.
- Nothing in sight for 8 seconds: a walk to where monsters usually stand, from the maps players share. After that, to rooms not seen yet.
- Some monsters must never notice us, such as the Dread Beasts of Eureka Orthos. Walks stay clear of them, and pass one only while it looks away. With the open exit past one, even rooms away, we stand back and watch it up to 45 seconds at a time for that moment. Others asleep on every way there are first pulled out from range, one by one, and fought away from it. One that walks toward a fight is never taken with the pack: tanks move away from it too.
- The Forgiven Doubts of Pilgrim's Traverse 61-64 are invisible until we're close, and notice us from every side. We count them among the monsters asleep all the same: walks go round them, and nobody but tanks fights next to one.
- The mandragoras an Alteration makes never attack first and die in a hit, so we walk up to them until we can hit them: nobody goes round them or counts them as guards. They count for the exit like any kill, so up to 70 yalms away they come first, unless another monster sleeps next to them or on the way.
- Monsters that hear: near them we walk instead of running. In a fight as well, from 50% HP, while no monster is casting and we have nothing to get away from. Tanks taking packs don't.

## 4. Tanks and packs

- Tanks take packs of three. Four with HP over 85% and both big defensives ready, but never from floor 141 in Palace of the Dead and 31 in Eureka Orthos.
- One at a time when: HP is under 60%, both big defensives are on cooldown, items are blocked, a monster has Berserk or Damage Up, a dangerous monster or a mimic is in the fight, or two monsters need the same interrupt.
- With one big defensive on cooldown, nothing is added to a fight under 85% HP (70% with ten instant potions or more).
- Anointed (a votive candelabra of Pilgrim's Traverse, a regen that fills our HP every few seconds): packs of six up to floor 60 and of four after, whatever the defensives and with items blocked too. The other reasons for one at a time still count, and under 35% HP nothing is added. No regen potion is opened with.
- Heaven-on-High and Pilgrim's Traverse 61-70, where plain attacks double: never four, and three only with both big defensives ready, else one at a time.
- Heaven-on-High and Pilgrim's Traverse from 71: always one at a time, unless Anointed.
- A crowd, three or more others within 18 yalms (Heaven-on-High and Eureka Orthos from 51, Pilgrim's Traverse from 61, not when Anointed): one is pulled out from range and fought away from the rest. If the fight starts among them, we back away the way we came, and nothing is pulled in on purpose while they're that close.
- A set where packs went badly drops to three only with both defensives ready, then to one at a time.
- Anzu (Palace of the Dead, 176-179) stuns, bleeds and hits hard: a tank never pulls it in as an extra, and pulls nothing in while it is in the fight. The same for Forgiven Spite (Pilgrim's Traverse, 72-75) and its circles, for Traverse Rider (81-85), whose knockbacks throw us into the others' attacks, for Invoked Succubus and Humbaba (84-89), and for Heavenly Onryo (Heaven-on-High, 61-69). Asleep next to another monster, any of these is pulled out on its own first.
- In a fight with room for more, the nearest safe monster is pulled in with the ranged attack.
- A Machinist uses nothing that splashes around the target (Checkmate, Double Check, Ricochet) while another monster sleeps within 6 yalms of it or of anything else on us, and for 2 seconds after.

- Every job but the tanks, off the boss floors: every skill goes at our own target. Left to itself, VBM sends the ones that hit several at whoever within 25 yalms stands closest together, asleep or not.

## 5. Who dies first

- Every job but the tanks stays on its target until it's dead, also with only one on us: VBM would go for whoever is closest, asleep or not.
- With two or more on us, the target is chosen by danger, and it only changes for a clear reason.
- A monster whose low-HP enrage has begun goes near the top of the list.
- First: monsters about to blow up, healers of other monsters, and those that keep Frostbite on us.
- Then: monsters that hurt us before, and the one that hits hardest for the HP it has left. How hard each one hits is measured on the fight recordings players share.
- Last: witched monsters and an Imp under Ice Spikes.
- Monsters that blow up on a timer are killed in time, or witched, petrified or stepped away from.
- No progress on a target for 45 seconds: we leave it for another.

## 6. Dodging

- Moves VBM doesn't know are dodged from the bestiary: behind it, out, in, or behind a wall.
- An attack on one half of the room: to the free side, never behind it. When the other half comes right after, we cross over as the first one lands.
- Traverse Tolba (Pilgrim's Traverse, 43-46): slow, but its normal attacks are very heavy. We go in to hit only while it casts, and leave two seconds before the cast ends. While it walks up, tanks, Vipers, Reapers and Samurai attack it from range. The last three do so with any monster they wait for after a pull. It is never an extra, and nothing is pulled in while it is on us. Of two, the target is the one our ranged attack reaches. Witched, it is harmless: tanks and melee go right up to it.
- A charge that comes back along its own line (Traverse Antlion): we stay behind its start until it's back.
- Hail of Heels (Forgiven Arrogance, Pilgrim's Traverse 73-76) lands four times: we stay behind it until the last. Out of another attack meanwhile, we go round its front.
- Heavenly Mammoth (Heaven-on-High, 74-77): once Wooly Inspiration has landed we stay over 8 yalms away for three seconds, until Tusk Butt, which has no cast, is over.
- A cone in front followed by one behind, the second with no marker (Creeping Combination and Poison Pollen Pair in Pilgrim's Traverse, Sewer Water in Eureka Orthos): once the first has landed we leave its back until the second one has come.
- A blast then a ring around it, or the reverse, the second with no cast (Forgiven Spite's Circles of Ablution, Pilgrim's Traverse 72-75): we cross over in the three seconds between, and so does every other dodge.
- On the floors where any area kills (Pilgrim's Traverse and Heaven-on-High from 51, Eureka Orthos from 31), a tank or melee stuns a monster whose area comes on top of another one.
- Several attacks at once: one spot safe from all. With no such spot, clear of the first until it lands, if there is time to leave the second after. After a knockback: a new way out. A wide blast counts until we are really out of it.
- VBM still, or shuffling within 1.5 y, in an area about to land: we walk out. Tanks only where areas kill (Orthos 31+, Heaven and Pilgrim's Traverse 51+). Sooner when it's two areas at once.
- Between fights an area cast on us from afar is left at once, tanks included. The rest waits until it lands.
- A cross (Forgiven Imparity's Rockslide) is left to VBM, which steps between two arms.
- An enrage at low HP that covers the room, with no wall to hide behind (Forgiven Grudge's Crystalline Stingers): we stay on the monster and kill it.
- Already clear of a cone: we stay there until it lands. No time to get behind the monster: the nearest way out, never through it. Its back inside another attack: out of both.
- A circle on a spot on the ground is left by its own middle, not by where the monster stands. After Moatmaker (Pilgrim's Traverse 36-39) a wider one comes on the same spot: we go 15 yalms away.
- Dodges go no farther than the attack, and check walls, traps and sleeping monsters. With time, the way that wakes nobody (not on a tank).
- Nowhere to hide in time: we fight on, and a tank's invulnerability covers a deadly hit. A wall doesn't stop the Traverse Gnoll's Maul (81-83): with no interrupt or stun we run 26 yalms away.
- Gazes: we fight on, then turn away for the last 1.5 s. A cone-shaped one is left by its side (the Heavenly Naga's: we turn away too). With another attack's area on us, we stop looking away 0.25 s after it.
- Some monsters blow up once dead (Huldu on 71-74 and Dreamer on 91-98 of Pilgrim's Traverse, two in Eureka Orthos). We leave the body at once, out of its reach or 11 yalms off.
- Pilgrim's Traverse 99: Spinelash goes down a gold line, so no window breaks. Bounds of Sin: out over the last pillar's place. Each Drain Aether gets its own touch.
- Before a boss's push: still, where it lands us clear of puddles. Twister (Orthos 40): off it till gone, 12 s.
- Fights near sleepers move to a quiet spot and stay there.
- Turned into an owlet or toad with two or more on us: we run until it ends.

## 7. Interrupts and stuns

- Interrupts are kept for casts that kill, take our actions away or cover the whole room. Others get one when nothing worse can come.
- They are asked for only with the monster in reach and in sight (3 yalms for tanks and melee, 25 for ranged).
- Temporary Misdirection (Saichania) counts as one that takes our movement away. Once it's on us, VBM does all the walking until it ends: only it can wait for the arrow to point the right way.
- Tanks walk up to 6 yalms to interrupt a room-wide blast and stay in reach until it's out. Their defensives wait for it until 2.4 seconds before the blast, or they'd take its turn. Not under Amnesia: straight to cover.
- With another attack about to land across the way to cover, we wait for it to land first, when there's still time for the walk after it.
- The stun is kept for an enrage that comes at low HP (Traverse Queen's Final Sting, 15%), from a quarter of its HP earlier. Only worse casts may use it meanwhile.
- An enrage nobody can run from (Final Sting on Pilgrim's Traverse 65-68): from that same moment its monster is killed first, and a tank's invulnerability goes up if the cast is about to land.
- Each monster's cast is judged by its own entry in the guide, not by another monster's move of the same name: Traverse Queen's Unfinal Sting is dodged, never stunned.
- Dangerous casts are stunned where the monster can be. One that resists isn't tried again.
- Pilgrim's Traverse and Heaven-on-High: BossMod no longer spends the interrupt on just any cast. With a Traverse Gnoll in the fight (81-83), interrupt and stun wait for its Maul, whatever else is cast.
- Passions' Heat (Invoked Succubus, Pilgrim's Traverse 84-86) leaves a debuff that kills whoever moves or acts. It's stunned if possible, or we go behind a wall in reach, where it does nothing, and fight on from there until 2 s before it lands (stuns, interrupts and the invulnerability to the end). Otherwise nothing at all from 2 s before it lands until it's gone: a skill used in the last second kills too. With two or more on us, a tank puts up its invulnerability first. Another area on us: out of it first, or invulnerability.
- Triple and Quadruple Blow (Invoked Humbaba, Pilgrim's Traverse 86-89) always end with Bellows, a cone in front of it that kills. Ranged jobs walk up to it during the blows: from there, behind it is one step away.
- Sickly Sneeze (Orthos Goobbue, Eureka Orthos 45-47) kills a tank too and shows no marker. Near its tip we step back out of reach instead of running behind it.
- Casters and healers have neither, and dodge.

## 8. Defensives

- Tanks: the short defensive before a big hit, with two or more on us, under 80% HP, or when EchoAI warns. Then Rampart, then the big one, never both at once.
- Reprisal with two or more in reach, never with a monster asleep in reach: it would wake it. A tank's area attacks also wait while two or more sleep in reach. Thrill of Battle under 50%.
- Invulnerability under 20% HP, or right before a cast that would kill, unless our walk to cover ends at least half a second before it lands.
- Caught inside an area as it lands, on the deep floors (Palace from 101, Heaven-on-High and Pilgrim's Traverse from 71, Orthos from 31): the invulnerability goes up in the last second, whatever HP is left. The same on 61-70 of Heaven-on-High and Pilgrim's Traverse, under 85% HP. Not on boss floors.
- Gudanna and Dendainsonne (Palace of the Dead, 80 and 180): the invulnerability is kept for Ecliptic Meteor once it wouldn't be back in time for it, and goes up 1.5 seconds before the hit, only under 85% HP. Under 20% HP it still goes up at any time. On 180 a Warrior also keeps Inner Release and its gauge from 25% of the boss's HP and spends them as the meteors begin.
- How hard each cast hits is measured, and shared between players. Before one that would leave us under 20%, a potion goes in.
- Tanks with one or two monsters on them hit one at a time while another sleeps within their AoE, if waking it makes more than they take at once, or with the exit open. With three or more on them the AoE goes on.
- Warrior, Dark Knight and Gunbreaker, on the deep floors: with three or more on us, all witched, one at a time from 50% HP, so that one is dead when the Witching wears off.
- Warrior: under Raw Intuition or Bloodwhetting, AoE from two monsters, because it heals more. Not when the line above says one at a time. On a boss it also throws its axe under Inner Release, while out of reach.
- Dark Knight: Abyssal Drain is kept as a heal.
- Paladin: Clemency in a fight, under 50% HP when no instant potion is about to be ready, under 35% in any case.
- Melee: Bloodbath with enough fight left to heal from it, under 75% HP, or 85% with two or more on us.
- Reaper, Samurai and Summoner: Arcane Crest, Third Eye (Tengentsu) and Radiant Aegis whenever they are ready with a monster on us, unless the fight is about over. Pictomancer: Tempera Coat the same way, under 90% HP. Black Mage: Manaward, under 80%.
- Raw Intuition, Sheltron and the big defensives are also used under the names they take from level 82 and 92 (Bloodwhetting, Holy Sheltron, Damnation, Guardian, Shadowed Vigil, Great Nebula).
- Ornamental Leafman (Pilgrim's Traverse, floor 10): a tank keeps Rampart, the big defensive and Reprisal for the moment its shrublets enrage, just after Leafmash. None ready with two or more alive: the invulnerability. Every job but White Mage and Scholar also keeps its burst for the shrublets, from when they fall until the next ones can be hit (a Warrior Inner Release and its gauge, a Machinist its tools, Queen and Hypercharge, a Viper Reawaken), and any Barkbalm held is burnt here, the last one too. Without one, a Mazeroot before the pull; and a Poisonfruit when two or more shrublets are about to enrage, or when we're about to lose.
- Bard, Machinist, Dancer: Second Wind under 50%. Dancer: Curing Waltz under 65%. Troubadour, Tactician and Shield Samba on packs, big casts and hard boss fights.
- Free skills nobody else presses: Warrior's Equilibrium under 55% HP, and Shake It Off under 65% with none of the defensives it would end up. Paladin's Bulwark with two or more on us or under 80%, not under Sheltron, and Divine Veil under 70%. Dark Missionary and Heart of Light with two or more on us or under 80%. Melee: Second Wind under 50%.
- Arm's Length, Feint, Dismantle and Addle take the edge off plain attacks, one at a time.
- With a Traverse Rider around (Pilgrim's Traverse, 81-85), Arm's Length is kept for Valfodr, which throws us up to three times: it goes up as the cast ends, unless Inner Release already covers it.

## 9. Potions and food

- Regen potions that drop (Palace of the Dead) are drunk freely: at the start of dangerous fights, and again when the regen ends.
- Regen potions that are mostly bought (the other dungeons) wait until the fight has really hurt. In Heaven-on-High and Pilgrim's Traverse, from floor 61, a little sooner: under 75% HP with three or more on us, about 67% with two or on a boss, 50% with one. Back to half HP when too few are left to last to the boss.
- A new one never goes over a regen with more than 3 seconds left.
- Instant potions (Hyper, Super, Max): with ten or more, under 80% HP in a fight. With fewer, later, or under 80% too when EchoAI warns. The last two wait for 50%.
- Resting with a regen running: no instant potion on top. Where HP doesn't come back by itself (Auto-heal Penalty, Accursed Pox), nothing is waited for but potions: an instant one ready within 15 seconds.
- Of the instant potions you hold, the one that heals you most goes first. Heaven-on-High counts Hyper, Super and Max.
- Palace of the Dead: a Hyper, Super or Max-Potion you brought is drunk under 30% HP in a fight, when its cooldown allows. Main-stat potions share that cooldown and come first on bosses.
- Main-stat potions: on bosses, on three or more past floor 50, or when the clock runs late. Not while you hold instant potions, which share the cooldown.
- Food is eaten when Well Fed has under five minutes left: the one you picked, or the best Vitality food in the bag. A coffer waiting for a pomander to be used goes first.

## 10. Resting

- Rest starts under 70% HP for damage dealers, 60% for tanks and healers. On deep floors 85% and 75%.
- It goes on for about another quarter of the HP bar. Melee get going at 80% above the deep floors.
- Healers, Paladin, Dancer and Red Mage heal themselves. Healers also cleanse.
- A monster within about 16 yalms and in sight: first to a quiet spot up to 26 yalms away, clear of possible traps. The same when one comes along while we rest, three times at most.
- Poison, Silence and other short debuffs are waited out, or cured with Echo Drops when it's Silence.
- Where HP doesn't come back by itself, a regen potion that's only bought is drunk under 60% HP when no instant one is about to be ready.
- With items blocked, fights start from 85% HP or more. Tanks and healers only from floor 51.
- From floor 61 in Heaven-on-High and Pilgrim's Traverse, tanks wait for a big defensive that is 15 seconds away or less.
- After a Raising: up to 90% first, and nothing new is woken until the Weakness is over (100 seconds), unless we're late or the way to the open exit is free. Not at a boss. Never more than 75 seconds in a row, and not again on a floor where HP doesn't come back.

## 11. Traps and walls

- An attack that throws us or draws us in, with a known or possible trap on the way: Arm's Length or Surecast goes up just before it lands, if ready.
- Walks avoid every spot where a trap can be. After a Safety there are none, after a Sight only the real ones. A walk to another room or to any open spot also ends clear of them; only a coffer, a monster or the way out can be right next to one.
- Standing still for 5 seconds in the opening between two rooms, out of combat: we walk 14 yalms on into the room we were coming to, when there is a way clear of possible traps. With the exit open the other way, we walk toward the exit instead. Once per opening, then the rules below.
- After getting stuck with a coffer within 45 yalms, it may be what we couldn't get to: the ones within 20 yalms of that spot are left. VBM opens no more on that floor, the core opens the other gold ones we come by.
- Stuck with possible traps next to us: a Safety with three or more around, else a Sight, else they are ignored for 12 seconds. With none next to us nothing is spent, and after 20 seconds we walk to another monster (or to the open way out) ourselves, or to another room when there is no other one to go for.
- A monster asleep on the way, and no way round it: the straight way is still taken, unless it's one that must not notice us.
- No clean way: another way round, up to 40 yalms longer if it wakes no more monsters, then a Safety or a Sight, then VBM, and last the way past the fewest spots. At most one on deep floors, three above with 80% HP. To an open exit, up to six from 90% HP once VBM has had half a minute.
- Stuck in one spot for 20 seconds with possible traps on every way out: the same Safety, Sight or 12 seconds of ignoring them, at once. After two of those on a floor, from 90% HP, the way past the fewest spots.
- With nothing between us and a spot up to 15 yalms away, we walk straight there. The route is planned only when something is in the way: a planned one may include a jump, and backs up for the run-up first.
- Corridors the floor doesn't have are known, and walks go through the middle of the open doors.
- No way on the map from where we stand, yet nothing between us and the goal: a few steps straight on, then the way is planned again.
- Running into a wall is noticed in a second and a half, and the character steps to where the room is. The same wall again: we walk somewhere else ourselves the third time, or already the second time with the exit open or in a form that kills, whose time is short.
- In a fight, 6 seconds without getting to the monster: we walk to it ourselves, around the possible traps. If that wakes others, only from the third try. In reach of it but out of its sight, a corner between us: 2 seconds (4 for ranged jobs), then round to it. The same before a fight, when the game refuses our shot for it. Neither while an attack is being cast between us and the monster, or where we'd stand to hit it: we wait outside until it has landed.
- Three Orthos Hoarhounds on us (45-49), tanks included: a Witching, a Lethargy, a Storms or a Dread at once, whatever our HP. Their Abyssal Cry stuns even through an invulnerability, and the bite after it kills.
- Stunned, asleep or petrified on the way to cover: not taken for a wall. We go on as soon as it's over.
- A walk that stops tries a jump, then a way round. The spot is remembered for the floor.
- Trap spots seen by players are added where Palantir knows few.
- A Warrior keeps Primal Rend while a possible trap lies between us and the target: its leap sets off whatever it passes. Otherwise it goes as soon as it's ready next to the target, unless an attack is about to land on us, and Primal Ruination right after it.
- Getting out of an attack we walk in a straight line up to 30 yalms when the way is open. If the walker takes over a third of a second to find a route, we set off straight meanwhile, if no wall is in between.
- Still next to a body about to blow up (Pilgrim's Traverse: Huldu on 71-74, Dreamer on 91-98) a second before it does: a tank's invulnerability goes up.

## 12. Coffers

- VBM opens the floor's coffers in our room and the next ones. The core takes those it leaves. VBM opens all or none: while one is left to the monsters asleep around it, the core opens the free gold ones within reach.
- While the exit is closed, the gold coffers within 45 yalms, 30 for tanks, are opened before the next fight, when nobody sleeps next to them or on the way. The same for silver on the floors where it's fetched off the way. A free votive candelabra comes before the next fight too, for tanks as well. One we had in sight is gone back for from up to 80 yalms, if the way is under 100 and wakes nobody: a ranged fight can end rooms away. With the set late only one within 5 yalms. Past 3 minutes on a floor it goes on for a quarter of the minutes the set has to spare, 3 more at most.
- Dropped by monsters: up to 30 yalms away, 15 above floor 180.
- With the exit open: any coffer that adds 25 yalms or less to the walk, 10 in a hurry or on the deep floors. Gold ones get the 25 on the deep floors too, with 5 minutes or more to spare in the set. Late, a gold one within 5 yalms is opened also before the exit is open. Gold ones up to 50 with 10 minutes or more to spare in the set, up to those same floors as the line below. Also those within 15 yalms of the exit, gone back for if a fight interrupts.
- Gold in other rooms, with the exit open, on every floor. With 10 minutes or more to spare and 80% HP (90% on the deep floors): those up to 80 yalms away and 100 on foot, only if nobody is asleep around it and the way there passes no possible trap and wakes no one.
- Gold with one or two asleep next to it, within 30 yalms and with the exit open: everyone but tanks pulls them away one by one first, with 10 minutes to spare and 70% HP. On every floor of Palace of the Dead, up to 70 in Heaven-on-High and Pilgrim's Traverse, never in Eureka Orthos.
- A magicite or a Poisonfruit that killed the whole floor: with ten minutes to spare, the other rooms are searched for gold, and silver where it's fetched, before the way out. From 80% HP these walks may pass up to three possible traps, one on the deep floors, when there is no way without. The same for a candelabra.
- Silver: from 85% HP, because some blow up. On Heaven-on-High and Pilgrim's Traverse 31-60 they're fetched from 45 yalms at 95% HP, resting first if one is near. On a climb the same goes for every floor, from 7 in Heaven-on-High, while there's room for a magicite or an incense.
- Late, on Eureka Orthos from floor 51: a silver coffer within 10 yalms is still opened with room for a demiclone and 95% HP.
- Silver is left with the aetherpool at 99/99, unless the dungeon's silver holds stones and there's room for one. Heaven-on-High title runs with three magicites, one of them not an Elder: it's opened while the exit's count is under 7, and if there's a magicite inside, a non-Elder one is used to make room. The same on Pilgrim's Traverse with three incenses, a Mazeroot first, then a Poisonfruit, never a Barkbalm: until then all three are kept. We stand still for it and open that coffer before the next monster. The free gold ones around it are still opened.
- Gold on Palace of the Dead 101-179 with no Steel for the boss: up to 50 extra yalms. From 131 a damage dealer's last Steel is kept for the boss, unless HP is under 25%.
- A possible trap on every way there: tried again from other places, five times at most.
- Monsters asleep around it: left, and taken once they're gone. A tank under Amnesia doesn't pull them out one by one when they are three or more.
- Three of its pomander already held: one of ours is used first, if that isn't a waste and we can get to the coffer, and it is opened 2.5 seconds later. If a fight or the open exit gets in between, we go back for it within 2 minutes and 30 yalms. On floors without items it's left.

## 13. Accursed Hoard

- After an Intuition the hoard is dug up before leaving the floor, if there are three free bag slots and a way without traps.
- Seen up to 100 yalms away. Out of sight again, we go back to it once it shows.
- Monsters asleep on the way there are pulled out from range first, one at a time. A tank taking packs walks in.
- It gets 45 seconds, fights not counted. Not on boss floors nor behind schedule.
- Its coffer is opened before anything else. The counter goes up when it's open.
- The game gives the sacks when the set is cleared. Between sets the appraiser opens them.

## 14. The exit and the end of a set

- The exit's room is guessed from the map before it's in sight.
- Monsters asleep next to the open exit are pulled one at a time until one is left. The same for two or more close together across the straight way there, seen from 40 yalms, and for a single one that our walk there can't help waking. The one chosen stays chosen until it's pulled or can't be. Tanks taking packs don't, unless one of them is a monster they fight alone (section 4): then those within 17 yalms of the exit count.
- Attacked on the exit with the transfer nearly done: we stay and fight there.
- On the exit and until the next floor is loaded, BossMod's walk from room to room is off: it could fail between two floors and stop working until reloaded.
- Fake exits (Heaven-on-High): a Safety disarms them. Without one, rest to 90-95% HP before stepping on. One that does nothing is left for the other.
- The last floor has no monsters: we walk to its exit and use it, because the climb only counts then.
- The last boss of Eureka Orthos and Pilgrim's Traverse is on 99. Its exit can be in sight before the fight: we still prepare for the boss, and use the exit only once it's down. A Barkbalm kept for it that wasn't used before the pull is used in the fight. We never leave from there: the way on to 100 is walked, and its exit used.
- Between two floors that take long to load, we wait a minute before thinking of leaving the duty.
- The Final Verse and its Quantum are separate duties, not part of the climb. The solo title doesn't need them, and we never enter them.
- Palace of the Dead with floor 100 as the goal: the game gives Lonely Explorer for a score past 100, so the run goes on after its boss until it ends. Then no new attempt starts.
- Bosses are fought by VBM with the plugin's help. You can choose to fight one yourself.
- Ornamental Leafman (Pilgrim's Traverse, floor 10), whose shrublets enrage: tanks and melee stay in reach of the boss until the last safe moment of an attack. A tank's burst comes back every 60 seconds and the shrublets every 56: once it would come more than 12 seconds after they fall it's kept whole for the next ones, and the Warrior's gauge goes on these. Every other boss: we walk out as soon as the attack is announced.
- Ogbunabali (Pilgrim's Traverse, floor 50): four seconds in the quicksand kill, whatever our HP. When what is left is just enough to reach the nearest rock, we go straight there and nothing else counts, not even an attack that lands on it.
- Attacks cast by the boss's helpers that can't be targeted are dodged by VBM alone.
- A floor without items, with the exit already open: a Serenity waits for the next floor, unless we hold three.

## 15. Pomanders and stones

- Using one roots us for about a second and a half: in a fight, never while standing in an attack that's about to land. Witching and Petrification may, because they stop the attack.
- Eureka Orthos title runs from floor 31, Auto-heal Penalty: monsters don't heal back up, so with two Storms held one goes at the start of the floor, and no Serenity after it.
- No Steel at low HP when the only monster on us dies within 4 seconds, unless HP is under 25%.
- A failed one is tried again. Ones used by hand or VBM count.
- After a Petrification the monsters are stone for 20 seconds: no resting, from one to the next and a hit each, until the exit opens.
- Palace title runs past 100, no Witching for the pack: a Rage on three monsters, or two under 75% HP; the last one on five, under 80%. Witched ones don't count.
- Three Witchings held: one goes on two monsters already, not three. Three Rages (Palace of the Dead title runs, 21-180): one for the kills, with three monsters near (not Alteration's), 60% HP and the Cairn far from open. Neither for tanks taking packs.
- Seven minutes left, boss not reached: the last Strength goes at once.
- Pilgrim's Traverse, bosses: Steel and Strength are renewed before the pull unless they last seven minutes more (four with only one held), and when they run out in the fight.
- After a Concealment (exit open, monsters asleep across the way) we walk straight onto the exit, using nothing: it'd show us.
- Heaven-on-High, up to floor 50: the last Serenity is kept, and two Raisings wait for the deep floors, except at low HP.
- Raising goes on early in title runs. Switched off, it waits for low HP.
- A Safety or a Sight counts only once the game has confirmed it.
- Flight (fewer monsters on the next floor) is kept for deep floors: before floor 101 of the Palace, 70 of Heaven-on-High and 70 of Pilgrim's Traverse one is used only with three in the bag, or when the set runs late. Eureka Orthos keeps one, up to floor 30.
- Alteration (a room of mimics or mandragoras on the next floor): only with three held, on title runs, for Palace floors 21-98 and up to 58 in Heaven and Pilgrim. Never before a boss or with a Flight. A Fortune goes on the next floor.
- Nybeth Obdilord (Palace of the Dead, 100): a Resolution for each wave of Corses. With only one, it waits for the last wave, or for our HP to fall under 50%, and a Lust goes on the first.
- A transformation made for kills goes straight at monsters. Any transformation is left under 40% HP, the one for kills under 25% in a fight, and with three on us not in its first 5 seconds. In a form, attacks of 30% HP or more are still dodged. The one for kills is also left before a boss, and at once on a floor with knockbacks disabled.
- Magicite and incense save a fight under 40% HP with two or more on us, under 20% with one, when no Raising is up. From floor 71, with two or more, they go sooner. A Poisonfruit on Pilgrim 81-98: at once with three on us, or two and a Passions' Heat about to hold us in the open. Pilgrim title runs, from floor 61: the last Barkbalm is only for 99.
- Whoever a stone calls never counts as a monster.
- Votive candelabras (Pilgrim's Traverse) are lit on every floor, up to 45 yalms away, 80 once the way out is open (60 if guarded), unless the set runs out of time. Monsters asleep next to one die first; once the way out is open only one or two, by tanks too: at 70% HP up to floor 70, from 71 a single one at 90%. A form one gave us lights nothing. With the way out open and time to spare it's dropped for a gold coffer, a useful silver one or another candelabra within 30 yalms with nothing asleep next to it.
- On a floor with a hidden map a Sight is used at once, or a Mazeroot from floor 61. Without either: to the closest monsters, then room to room until the way out is in sight.
- Outside a fight, stones wait for the character to stand still. With the exit about to open (7 of 11), no demiclone is called for the floor.
- In Heaven-on-High, Komainu, Inugami and Senri are visited for their buff when one is within 45 yalms and the way is safe.

## 16. Between sets

- Potions: with fewer than 20 left and something to trade for them, we go out and buy, in stacks of 20. Up to 80 before the sets that drink them freely. Once out for them we always buy, even if a sack opened on the way held a few.
- Sacks go to the appraiser, with at least two free bag slots. Its list is closed 3 seconds after the last one.
- Tomestones: if you turn it on, Knightshopper buys your list when they reach the number you set. It only buys for plugins you add under its Settings > IPC: if ours is missing, the settings and the start of a run say so.
- After a lost title run: again, another job, close the game, shut down the PC, or stop and go home, to an inn you pick or to the Free Company's house, as you chose. The trips need Mapping the Realm; if one fails, we stay where we are.
- Two title runs can be kept, one per save slot. You're asked before anything resets one.
- A solo run you started by hand can be made the title run: pick its floor and slot in the main window. The slot our last run ended in isn't the one suggested. Until then it's played to the end of its set, and the plugin stops there without touching any save.
- Changing the slot while standing at the entrance takes effect at once. If the game refuses a slot four times in a row, the plugin stops and says so; if it was for a run of yours, you can pick the other slot.

## 17. What it learns and shares

- On your PC: how each play style goes per role and set, how hard casts hit, which monsters are dangerous, and the HP at which emergency pomanders go up.
- From other players, once enough of them agree: the same things, used as a warning. What your own runs show always counts more.
- Shared, unless you turn it off: floors, maps, fights and that a run is going on, under a random id. No character name, world or chat.
- "Report a bug", in the overlay and in Diagnostics, sends what you write and, if you leave it on, the plugin's log. Only when you press Send, and without your character name or Windows user name.
- After a report the plugin asks the site for an answer at the start and every half hour, for 60 days, with the same random id. Without a report it asks once at the start, if the anonymous stats are on. An answer shows as "The dev has responded" in the overlay and the main window: a click opens it, with where the report stands. It shows again when that changes.
- EchoAI also follows the monsters that walk about. With one or two on us, when another will come within reach in the next 8 seconds, the fight moves off its path, to a spot no wall, trap or sleeping monster spoils, up to 12 times a floor. It goes by the round that monster has already walked on this floor, or straight on. Not while a tank takes packs, during an attack, before the ring that follows a Traverse Talos's Accelerate (Pilgrim's Traverse 61-69) or behind schedule, and at most five times a floor with the other moves away from monsters.
- The overlay lists the last five decisions and why, at the top of the EchoAI section: a coffer opened or left, a rest, a dodge, a defensive, a pomander used or kept. What still holds is lit, the rest shows how long ago it was. These are the plugin's own rules, not EchoAI's warnings. It can be turned off in Settings.
- EchoAI looks at every fight ten times a second and says how likely HP is to fall under 30% within ten seconds. From about 10% it warns: a tank's short defensive and a spare instant potion go in sooner. The overlay turns red and says so only from 30%. The shared recordings also hold what the plugin chose (pack size, rests, pomanders, stones) and what it had at that moment, for EchoAI to learn from.
