module
public import Veil

@[expose] public section
namespace TlaLinkOnce

def initial : String := "empty"

def publishEnabled (status : String) (won : Bool) : Bool :=
  won == (status == "empty")

def publish (status : String) (won : Bool) : String :=
  if won then "published" else status

def startEnabled (status : String) : Bool :=
  status == "published"

def start (_status : String) : String := "running"

def settleEnabled (status : String) : Bool :=
  status == "running"

def settle (_status : String) : String := "settled"

def canWait (status : String) : Bool :=
  status == "settled"

def view (status : String) : String := status

end TlaLinkOnce
