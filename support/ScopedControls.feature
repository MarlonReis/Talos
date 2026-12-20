# language: en
@Desktop @Scoped
Feature: Scoped controls
  As a test author
  I want to act on one of two identical controls by naming the panel that holds it
  So that the other panel is never touched

  Rule: A scope selects one control among identical ones

    @SCP-001
    Scenario: Two panels contain a save button
      Given the address and contact panels both have a save action
      When I save the address
      Then the address is saved exactly once
      And the contact details remain unchanged
