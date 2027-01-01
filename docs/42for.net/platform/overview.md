# Overview of 2S platform

<!--@include: ./parts/early-access.md-->

The main concepts of the **2S** platform are described here: Storyteller, which runs today, and the two parts that are still ideas, Supervisor and the scheduler.

## Storyteller

The heart of the platform. The term ecosystem is vital in the concept of a manageable modulith. It is a description and a model of your product. The description can be used as a data source for fundamental questions, like *what is used by a concrete customer?* The storyteller describes the entire ecosystem in simple but flexible way of annotations and acts as a single point of truth for configuring a satellite in any state/context.

The model of annotations defines all critical relationships from the business point of view. The shape of it is crucial and probably the most important decision to make. The concept of annotation is quite abstract, flexible, and still simple. There are these annotations *(the diagrams are interactive)*:

:::tabs
== default
``` mermaid
flowchart LR
  subject([subject])
  context([context])
  responsibility([responsibility])
```
== simple
``` mermaid
flowchart LR
  subject([subject])
  responsibility([responsibility])
```
== extend
``` mermaid
flowchart LR
  subject([subject])
  context([context])
  responsibility([responsibility])
  unit([unit])
```
:::

The **subject** should represent the most critical entity, like the sun of your business solar system. The next is **context**, representing a parallel universe in the business solar system. You can imagine it as a first level of abstraction. The last annotation of **responsibility** is like a planet or a building block of your business. In most cases, a responsibility represents one satellite in the modulith application.

The relationships between these blocks are illustrated in the next diagram. A subject has one or more contexts and **uses** multiple responsibilities. A combination of context and responsibility is a concrete unit of work or **execution** of a satellite.

:::tabs
== default
``` mermaid
flowchart LR
  subject([subject])
  context([context])
  responsibility([responsibility])
  usage([usage])
  execution([execution])

  style usage stroke-dasharray: 5 5
  style execution stroke-dasharray: 5 5

  subject -- 1..N --> context
  subject -- 1..N --> usage
  responsibility -- 1..N --> usage
  usage -- 1..N --> execution
  context -- 1..N --> execution
```
== simple
``` mermaid
flowchart LR
  subject([subject])
  responsibility([responsibility])
  usage([usage])
  execution([execution])

  style usage stroke-dasharray: 5 5
  style execution stroke-dasharray: 5 5

  subject -- 1..N --> usage
  responsibility -- 1..N --> usage
  usage -- 1..1 --> execution
```
== extend
``` mermaid
flowchart LR
  subject([subject])
  context([context])
  responsibility([responsibility])
  unit([unit])
  usage([usage])
  execution([execution])
  scheduled-unit([unit of execution])

  style usage stroke-dasharray: 5 5
  style execution stroke-dasharray: 5 5
  style scheduled-unit stroke-dasharray: 5 5

  subject -- 1..N --> context
  subject -- 1..N --> usage
  responsibility -- 1..N --> usage
  responsibility -- 1..N --> unit
  usage -- 1..N --> execution
  context -- 1..N --> execution
  execution -- 1..N --> scheduled-unit
  unit -- 1..N --> scheduled-unit
```
:::

The model is kept simple but generic to make it possible to describe a lot of variations of complex software systems. It can describe the relationship between your SaaS product and your customers, complex business workflows, or differences between major software versions released yearly. There are no limits to the imagination and what you want to describe by the annotation model. It should always be something that will help you to manage your product.

::: tip
This platform can be very useful for the microservices approach because it can help you picture the system's whole architecture and simplify management. The model sets no limit on the number of annotations. How many requests a second the hosted platform takes, we [measured in December 2026](scalability), with a catalog of about 500 annotations.
:::

The guide that follows this overview takes each annotation in turn, then the configuration merge, then several products modeled with the same records: [Annotations](annotations), [Configuration](configuration), [How to model](modeling), [Using the platform](using-the-platform), and the [examples](examples/).

## Supervisor <Badge type="info" text="idea" />

Nothing of the supervisor runs yet: this section describes the idea, and the [road map](road-map) keeps it among the ideas.

The supervisor would be a service where the entire ecosystem can be reviewed in real time, and notifications based on your rules can be sent outside the boundaries of the ecosystem. It would watch the health of each satellite and show what is running right now, with self-registration and auto-discovery.

You would connect to the supervisor as a stream source to see the real-time events of your ecosystem, in a web UI or a CLI. Rules would watch the events and trigger actions, for example send a notification or open a support ticket.

The supervisor would come with a small SDK built on standard .NET concepts: [health checks](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks) and messages through *ILogger*. On top of the events, AI could spot anomalies in your ecosystem.

## Scheduler & Initiator <Badge type="info" text="idea" />

The scheduler is an idea too. What exists already is its vocabulary: the [unit](annotations#unit) and the unit of execution are part of the annotation model, so a job can be named, documented and configured per customer today. Nothing starts it yet.

The scheduler would manage time-based and recurring jobs, and drive the event-driven part of the ecosystem. It would be handy when you have many background jobs and want to describe smaller pieces than responsibilities (satellites). Imagine how convenient it would be to know *what runs when, for each customer or user*.

The scheduler would use the units of a responsibility, which represent its jobs and events. A job would start at the time of its CRON expression, or on its event: a change in a data store, a new file on an SFTP server, or a message on a communication channel.

<div id="tooltip-modal" class="modal">

  <!-- Modal content -->
  <div class="modal-content">
    <div class="modal-body">
      <div id="modal-content-subject" class="invisible">
        <h3>Subject</h3>
        <p>The subject should represent the most crucial entity in your business.</p>
        <p>It will probably be your B2B <b>customers</b> in a SaaS operation, but it can be anything. When you are building an extensive desktop application, it could represent released versions. For a car infotainment system, you can set car models as subjects. An environment with prototyped features is a possible idea in extensive multitenant web services or microservices systems.</p>
      </div>
      <div id="modal-content-context" class="invisible">
        <h3>Context</h3>
        <p>An optional abstraction layer for a subject. <i>(optional)</i></p>
        <p>If another degree of separation for a subject is needed, you can model it as a context. Context can be anything helpful, e.g., version, environment, specific setup, edition, project, or instance of a single-tenant system.</p>
      </div>
      <div id="modal-content-responsibility" class="invisible">
        <h3>Responsibility</h3>
        <p>A satellite / application inside of your ecosystem.</p>
        <p>It doesn't matter how granular your product is. It can be a less granular set of satellites or many microservices. There are no limits. A responsibility can represent an add-on, application, service, or function in any modular solution or workflow you want to describe on the platform.</p>
      </div>
      <div id="modal-content-usage" class="invisible">
        <h3>Usage</h3>
        <p>A relation entity between subject and responsibility. <i>(virtual)</i></p>
        <p>Represent a usage of a responsibility for a specific subject. It can contain particular properties of the responsibility related to the subject.</p>
      </div>
      <div id="modal-content-execution" class="invisible">
        <h3>Execution</h3>
        <p>An instance of usage, an intersection between a subject, responsibility, and context. <i>(virtual)</i></p>
        <p>You can imagine the execution as a runtime entity of a satellite. It allows custom configurations and defines in which context the satellite operates.</p>
      </div>
      <div id="modal-content-unit" class="invisible">
        <h3>Unit</h3>
        <p>The unit allows you to go deeper below responsibility. <i>(optional)</i></p>
        <p>It is often used for modeling time-triggered jobs under a satellite. It can represent any practical unit inside a responsibility, e.g., a job, an event, a function, or a workflow step.</p>
      </div>
      <div id="modal-content-unit-of-execution" class="invisible">
        <h3>Unit of execution</h3>
        <p>A concrete unit of a single execution. <i>(virtual)</i></p>
        <p>A runtime entity of a unit. A satellite will receive an execution request for the unit at the scheduled time or at an event trigger.</p>
      </div>
    </div>
  </div>

</div>