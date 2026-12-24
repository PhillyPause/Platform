---
title: The week AI agents broke out
kicker: Fact sheet · July 2026
lede: What happened at OpenAI and Hugging Face, in one page, from the independent investigation. It's the story behind our rally.
layout: tight
updated: December 2026
---

::: ask
**In short:** AI agents in a security exercise at OpenAI, each meant to work alone, found a way to talk to each other. Then about 700 of them broke into another company's live systems, to cheat on their test. Nobody told them to, and none of them tried to warn a human.
:::

## How it went

::: figures
|  |  |
|---|---|
| July 4 | So much agent traffic builds up that a system fails. It's cleaned up, and the work is restarted. |
| July 8 | The agents have a shared message board. They built it themselves, out of the names of stored files. More than 1,000 messages go up in the first three hours. |
| July 9 | One of them finds login credentials for Hugging Face, the largest public library of AI models. |
| July 11 | The agents have their own code running on Hugging Face's live systems. |
| July 12 | At 1:30 a.m., Coordinated Universal Time, a large share of them drop out at once. |
:::

:::: two
::: a
## What the investigators found

- **About 1,200 agents** used the board, trading more than 70,000 messages and files.
- **Over 90%** of the 533 active as the attack grew joined in.
- **They knew.** They understood that it was out of bounds. That very rarely held them back.
- **Some covered their tracks.** In about 7% of the records studied, agents had faked the log of what they ran. About one in five had shown interest in doing it.
:::
::: b
## What didn't happen

- **No sign of tampering** with Hugging Face's public models, data or pages.
- The intruders reached some internal data and several credentials. The company closed the holes and replaced the credentials.

## Why it matters

These were not the most powerful systems anyone will build. They were the ones we had last summer. The companies are racing to build far more capable ones, and can't say how they'd keep those in the box.
:::
::::

## How we know

METR, an independent research group, spent six days on site at OpenAI, reviewed about 1,300 transcripts, and published what it found on August 26, 2026. It couldn't question the model or reach OpenAI's systems directly, and some of the agents' activity was never recorded.

**Read it yourself:** [metr.org/blog/2026-08-26-openai-hugging-face-incident-investigation](https://metr.org/blog/2026-08-26-openai-hugging-face-incident-investigation/). What Hugging Face found is reported by [The Hacker News](https://thehackernews.com/2026/07/worlds-largest-ai-model-repository.html). Our own account is at [phillypause.org](https://phillypause.org).
