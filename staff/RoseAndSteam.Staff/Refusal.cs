namespace RoseAndSteam.Staff;

// Its message is shown to the person, so it must never hold what they typed or a
// message from the database or another service
public class Refusal(string message) : Exception(message);
