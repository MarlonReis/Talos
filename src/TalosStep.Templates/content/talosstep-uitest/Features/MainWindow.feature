# language: en
@Sample
Feature: Main window

  @Smoke @SAMPLE-001
  Scenario: Open the application
    Given the application is open
    Then I keep a picture of the window

  @SAMPLE-002
  Scenario: Open the application again
    Given the application is open
    Then I keep a picture of the window
