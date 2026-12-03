# Notification Service

Sends a confirmation to the customer when a booking is confirmed. It only reacts to events and has
no REST endpoints of its own and no database.

## Responsibilities

- Listen for `booking.confirmed` from Booking Service
- Send the confirmation on every channel: email and SMS
- Retry a failed sending without affecting the booking

## Events (RabbitMQ)

| Direction | Routing key | Queue |
|---|---|---|
| Consumes | `booking.confirmed` | `notification-service.booking-confirmed` |

The queue is durable. If Notification Service is down, the messages wait in the queue and are
handled when it starts again, so a booking is never affected by a notification problem.
Messages that cannot be handled go to the dead-letter queue `carrental.dead-letter`.
The message format is described in [`../CarRental.BookingService/asyncapi.yaml`](../CarRental.BookingService/asyncapi.yaml).

## Sending and retries

Each channel is an `INotificationSender` (`EmailNotificationSender`, `SmsNotificationSender`).
A channel that fails is tried up to 3 times with 2 seconds between attempts. If one channel keeps
failing, the other channels are still sent, and the message is still acknowledged, so it is not
handled again and again.

The senders only write to the log for now. A real email or SMS provider can be plugged in by adding a
new `INotificationSender`, without changing the rest of the service.

## Data

No database, by design. Retry state is only kept in memory while a message is being handled.

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `RabbitMQ:Host`, `Port`, `Username`, `Password` | `RabbitMQ__Host` … | RabbitMQ connection |

## Run

With the whole system: `docker compose up -d --build`. The sent notifications can be seen in the log:

```
docker compose logs -f notification-service
```

Alone from Rider: `docker compose up -d rabbitmq`, then run the project.

## Scaling

The service only does work when there are messages in its queue. In Kubernetes it is meant to run as
a KEDA ScaledJob on the queue length (the serverless part of the system), so no pod runs while the
queue is empty.

## Tests

```
dotnet test CarRental.NotificationService.Tests
```

The tests check that a confirmation is sent on every channel, that a failing channel is retried
until it succeeds, that it stops after 3 attempts without throwing, and that one failing channel
does not stop the others.
