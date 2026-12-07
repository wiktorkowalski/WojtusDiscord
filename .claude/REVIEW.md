# Review rules

Read by the CI Claude review (github-workflows `claude-code-review.yml`). It comes from the
base branch, so a PR cannot change the rules it is reviewed by. These rules come from bugs
that passed review: each one was consistent with the repo and wrong about the outside world.

## DSharpPlus (nightly builds)

- A `DSharpPlus` / `DSharpPlus.Commands` version bump: read the upstream diff between the
  two nightlies. Nightlies have no git tags: take each one's commit from its nuspec
  (`https://api.nuget.org/v3-flatcontainer/dsharpplus/<version>/dsharpplus.nuspec`,
  `<repository commit="...">`), then `gh api repos/DSharpPlus/DSharpPlus/compare/<old-sha>...<new-sha>`.
  Check connect / disconnect / dispose order against `DiscordHostedService.StopAsync` and DI
  dispose. #515 → #518: nightly-02624 made `Dispose` disconnect again after `StopAsync`,
  so every stop logged a Fatal and exited 134.
- A new `DiscordClientBuilder` call (`ConfigureLogging`, `ConfigureServices`, ...): read
  the builder source at the pinned nightly and list what else it changes. #506 → #508:
  `ConfigureLogging` also removed the default logger, so the client container wrote no
  log lines to the console or Loki.

## Anthropic models and prices

- A new or changed model id, price or limit (`ConversationOptions.Prices`, effort,
  token limits): check it on https://platform.claude.com/docs/en/about-claude/pricing
  (or the models overview) and cite the URL. Never accept "same as the previous model".
  #436 → #510: the Sonnet 5.5 cache-read price was copied from Sonnet 5 and was 2x too high.

## Logging and shutdown

- A logging filter, provider or level change: check that the console / Loki output
  still has the lines it had before, not only that the metric counters still count.
- A shutdown path change: check what still runs after `StopAsync`, including DI dispose.
