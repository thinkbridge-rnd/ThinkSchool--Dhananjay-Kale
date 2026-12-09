\# Why Rich Domain Model?



The rich domain model makes the Quote entity responsible for protecting its own business rules instead of relying on the API or controller to validate everything.



In the previous anemic model, Quote mainly contained public properties. Any part of the application could create or modify a quote without the entity enforcing its rules.



After refactoring, quote creation goes through the static factory method `Quote.Create(author, text)`. It validates that the author contains 1–200 characters and the text contains 1–1000 characters. Invalid input returns a domain error instead of creating an invalid object.



The Text property is immutable after creation, while the author can be updated through a dedicated domain method. The entity also controls soft deletion through its `Delete()` method and `IsDeleted` flag. The repository persists this state instead of physically removing the record.



For example, in the anemic model, an API update could accidentally replace the original quote text. This could overwrite a user's saved content without any domain protection. In the rich model, the entity does not expose an operation to change Text, preventing that bug at the domain level.



I learned that a rich domain model keeps business rules close to the data they protect, improves consistency, and makes invalid operations harder to perform.

