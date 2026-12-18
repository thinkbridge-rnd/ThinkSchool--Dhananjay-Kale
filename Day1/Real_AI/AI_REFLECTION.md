# AI Reflection

**What Claude got right:** The task assigned Round 1 to Claude Code, but Copilot's agent wrote my first Strategy Pattern version, so I later ran a Claude-led review and refactoring. Claude kept the parts that worked: `IDiscountStrategy`, its three classes and their registrations. It moved coupon selection into a small `CalculateDiscount` method. It also found two real bugs by sending requests to the running API: a `null` item and a huge combined quantity both returned 500. Both now return 400 and have tests.

**The bug an AI tool introduced:** I had told Copilot not to edit my old tests, so it added a second `OrderService` constructor that created the strategies with `new`. Everything compiled and passed, but it bypassed dependency injection. I later asked Claude to evaluate that constructor, and Claude removed it.

**What Copilot saved time on:** Copilot drafted tests for negative quantity, zero quantity and invalid product IDs in one reply. I did not apply them that day, and my logs do not show who typed the version I saved later.

**The subtle mistakes:** Copilot's drafts checked only for `ArgumentException`, not the message or that `SaveOrderAsync` was never called. Claude added those checks, but it also wrote that one SAVE10 test proved all the registrations. Removing SAVE5 and WELCOME from a copy still passed every test, so a new test now checks all three.

**At 2 AM IST:** I would choose Claude Code, because it can trace a failure from controller to repository, run the tests and check a fix. I would still read every diff, because passing tests missed mistakes from both tools.
