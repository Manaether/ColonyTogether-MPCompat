# ColonyTogether multiplayer changes

Before choosing a fix or changing a module, use the `rimworld-mp-context` skill when available and read [MULTIPLAYER-CONTEXTS.md](MULTIPLAYER-CONTEXTS.md). The repository guide works independently of the skill. Start with the affected rows, state the player benefit, who owns each piece of state, the relevant cases and the expected outcome for another controller. Check current native support before adding or retaining a relay.

Reproduce the problem in a disposable fixture, then exercise the intended action and a denied or stale case. Cover adjacent modules where the action crosses boundaries. Distinguish offline coverage from live host and guest verification. Preserve preferences, user data and stable package IDs. Document any change to action versions, save compatibility and rollout.

Keep a review row for each module. See [tools/README.md](tools/README.md) for running probes and recording results. Follow the user's scope for installation, publication and live sessions.
