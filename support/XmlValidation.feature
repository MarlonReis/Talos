# language: en
@Desktop @XML
Feature: XML document validation
  As a payroll analyst
  I want to validate a file before submission
  So that I can correct errors before sending it

  Background:
    Given the XML validator is ready

  Rule: Only well-formed Demo documents with a non-empty id are accepted

    @Smoke @XML-001
    Scenario: Accept a valid XML document
      Given I have a valid XML document
      When I validate the file
      Then the document is accepted
      And I see a success message

    @Negative
    Scenario Outline: <caseId> - Reject <problem>
      Given I have the following XML file
        """xml
        <content>
        """
      When I validate the file
      Then I see the following validation result
        | field   | value       |
        | status  | rejected    |
        | message | invalid XML |
      But I do not see a success message

      # Each row runs in a new session.
      Examples: Invalid documents
        | caseId  | problem            | content          |
        | XML-002 | an empty id        | <Demo id="" />   |
        | XML-003 | an unexpected root | <Other id="1" /> |
        | XML-004 | malformed XML      | <Demo id="1">    |

  Rule: A missing file is distinct from an invalid document

    @Negative @XML-005
    Example: The selected file no longer exists
      Given I have selected a valid XML file
      * the selected file has been deleted
      When I validate the file
      Then I see a file not found message
      But I do not see an invalid XML message
